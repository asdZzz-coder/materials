using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using materials.Models;
using materials.Services;

namespace materials
{
    /// <summary>
    /// 出料的選料視窗：左邊篩分類、上面搜尋，可以一次勾好幾項，按「加入」才放進出料清單。
    /// 只列有庫存的物料；已經在出料清單裡的顯示「已在清單」，不能再勾。
    /// </summary>
    public partial class PickItemsWindow : Window
    {
        /// <summary>
        /// 清單的一列，每次重新列出都建新的（螢幕閱讀器才不會沿用舊的列）；
        /// 勾選狀態記在視窗的 _picked，換分類或搜尋時不會不見。
        /// </summary>
        private sealed class PickRow : INotifyPropertyChanged
        {
            private bool _isChecked;
            private readonly Action<PickRow> _changed;

            public PickRow(MaterialItem item, bool alreadyAdded, bool isChecked, Action<PickRow> changed)
            {
                Item = item;
                AlreadyAdded = alreadyAdded;
                _isChecked = alreadyAdded || isChecked;
                _changed = changed;
            }

            public MaterialItem Item { get; }
            public bool AlreadyAdded { get; }
            public bool CanPick => !AlreadyAdded;

            /// <summary>名稱下面的小字：規格 · 分類。</summary>
            public string SubText => string.Join(" · ", new[] { Item.Spec.Trim(), Item.Category.Trim() }.Where(s => s.Length > 0));

            public bool IsChecked
            {
                get => _isChecked;
                set
                {
                    if (_isChecked == value || AlreadyAdded) return;
                    _isChecked = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
                    _changed(this);
                }
            }

            public event PropertyChangedEventHandler? PropertyChanged;

            // 螢幕閱讀器與 UI 自動化讀到的名稱
            public override string ToString() => StockService.ItemDisplay(Item.Name, Item.Spec);
        }

        private const string AllDisplay = "全部物料";
        private const string UncategorizedDisplay = "未分類";

        private readonly IReadOnlyList<MaterialItem> _items;
        private readonly HashSet<MaterialItem> _added;
        private readonly int _stockedCount;
        // 勾選的先後順序 = 加進出料清單的順序
        private readonly List<MaterialItem> _picked = new();
        private CategoryFilter _category = CategoryFilter.All;
        private List<PickRow> _shown = new();

        private PickItemsWindow(IReadOnlyList<MaterialItem> items, IReadOnlyList<string> categories, IEnumerable<MaterialItem> alreadyAdded)
        {
            InitializeComponent();
            _items = items;
            _added = alreadyAdded.ToHashSet();

            // 分類：全部 / 各分類 / 未分類，只列有可出料物料的分類，數字是有庫存的項數
            var stocked = items.Where(i => i.Quantity > 0).ToList();
            _stockedCount = stocked.Count;
            var list = new List<CategoryItem> { new(CategoryFilter.All, AllDisplay, stocked.Count) };
            list.AddRange(categories.Select(c => new CategoryItem(CategoryFilter.Of(c), c, stocked.Count(CategoryFilter.Of(c).Matches)))
                                    .Where(c => c.Count > 0));
            int uncategorized = stocked.Count(CategoryFilter.Uncategorized.Matches);
            if (uncategorized > 0) list.Add(new CategoryItem(CategoryFilter.Uncategorized, UncategorizedDisplay, uncategorized));
            CategoryList.ItemsSource = list;
            CategoryList.SelectedIndex = 0;

            Refresh();
            Loaded += (_, _) => SearchBox.Focus();
        }

        /// <summary>
        /// 顯示選料視窗；按「加入」時回傳新勾選的物料（依勾選順序），取消則回傳空清單。
        /// </summary>
        /// <param name="alreadyAdded">已經在出料清單裡的物料（顯示「已在清單」）。</param>
        public static List<MaterialItem> Ask(Window owner, IReadOnlyList<MaterialItem> items, IReadOnlyList<string> categories,
            IEnumerable<MaterialItem> alreadyAdded)
        {
            var w = new PickItemsWindow(items, categories, alreadyAdded) { Owner = owner };
            return w.ShowDialog() == true ? w._picked.ToList() : [];
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            WindowTheme.ApplyTitleBar(this, "AppBgBrush");
        }

        private void RowChanged(PickRow row)
        {
            if (row.IsChecked) { if (!_picked.Contains(row.Item)) _picked.Add(row.Item); }
            else _picked.Remove(row.Item);
            UpdateSummary();
        }

        /// <summary>依分類與搜尋重新列出物料。</summary>
        private void Refresh()
        {
            _shown = StockService.Pickable(_items, _category, SearchBox.Text)
                                 .Select(i => new PickRow(i, _added.Contains(i), _picked.Contains(i), RowChanged)).ToList();
            ItemList.ItemsSource = _shown;
            ItemScroll.ScrollToTop();
            SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

            EmptyText.Text = _stockedCount == 0 ? "目前沒有庫存大於 0 的物料"
                : "沒有符合的物料\n（庫存是 0 的不會列出）";
            EmptyText.Visibility = _shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateSummary();
        }

        private void UpdateSummary()
        {
            SummaryText.Text = _picked.Count > 0 ? $"已勾選 {_picked.Count} 項" : "勾選要出料的物料（可以多選）";
            OkText.Text = _picked.Count > 0 ? $"加入 {_picked.Count} 項" : "加入";
            OkButton.IsEnabled = _picked.Count > 0;
            SelectAllButton.IsEnabled = _shown.Any(r => r.CanPick && !r.IsChecked);
            ClearButton.IsEnabled = _picked.Count > 0;
        }

        private void CategoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CategoryList.SelectedItem is not CategoryItem item) return;
            _category = item.Filter;
            if (IsLoaded) Refresh();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (IsInitialized && _added != null) Refresh();
        }

        // 搜尋框按 ↓ 移到清單第一項（之後用 ↑↓ 移動、空白鍵勾選、Enter 加入）
        private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Down || _shown.Count == 0) return;
            (ItemList.ItemContainerGenerator.ContainerFromIndex(0) as UIElement)?.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            e.Handled = true;
        }

        private void SelectAll_Click(object sender, RoutedEventArgs e)
        {
            foreach (var row in _shown.Where(r => r.CanPick)) row.IsChecked = true;
        }

        private void Clear_Click(object sender, RoutedEventArgs e)
        {
            foreach (var row in _shown.Where(r => r.CanPick)) row.IsChecked = false;
            _picked.Clear(); // 目前沒列出的也一起清掉
            UpdateSummary();
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            if (_picked.Count > 0) DialogResult = true;
        }
    }
}
