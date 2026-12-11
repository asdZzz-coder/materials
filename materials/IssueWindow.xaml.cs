using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using materials.Models;
using materials.Services;

namespace materials
{
    /// <summary>出料視窗填的內容。</summary>
    public record IssueInput(DateTime Date, string Taker, string Purpose, List<IssueLine> Lines, bool OpenSlip);

    public partial class IssueWindow : Window
    {
        /// <summary>出料品項的一行（數量先以文字保存，按「出料」時才檢查）。</summary>
        private sealed class LineRow : INotifyPropertyChanged
        {
            private string _quantityText;

            public LineRow(MaterialItem item, string quantityText)
            {
                Item = item;
                _quantityText = quantityText;
            }

            public MaterialItem Item { get; }
            public string Display => StockService.ItemDisplay(Item.Name, Item.Spec);
            public string Unit => Item.Unit;

            /// <summary>數量已經填到庫存上限。</summary>
            public bool AtLimit => materials.Services.QuantityText.TryParse(_quantityText, out var q) && q >= Item.Quantity;
            public bool CanIncrease => !AtLimit;
            public string StockDisplay => AtLimit ? $"庫存 {Item.QuantityDisplay}（已到上限）" : $"庫存 {Item.QuantityDisplay}";

            public string QuantityText
            {
                get => _quantityText;
                set
                {
                    _quantityText = value;
                    OnChanged();
                    OnChanged(nameof(AtLimit));
                    OnChanged(nameof(CanIncrease));
                    OnChanged(nameof(StockDisplay));
                }
            }

            public event PropertyChangedEventHandler? PropertyChanged;
            private void OnChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        private readonly IReadOnlyList<MaterialItem> _items;
        private readonly IReadOnlyList<string> _categories;
        private readonly IReadOnlyList<StockRecord> _records;
        private readonly ObservableCollection<LineRow> _lines = new();
        private IssueInput? _result;

        private IssueWindow(IReadOnlyList<MaterialItem> items, IReadOnlyList<string> categories, IReadOnlyList<StockRecord> records,
            MaterialItem? first, bool openSlip)
        {
            InitializeComponent();
            _items = items;
            _categories = categories;
            _records = records;
            LineList.ItemsSource = _lines;
            _lines.CollectionChanged += (_, _) =>
            {
                LinesEmpty.Visibility = _lines.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                ErrorText.Visibility = Visibility.Collapsed;
            };
            if (first != null && first.Quantity > 0) AddLine(first);
            LinesEmpty.Visibility = _lines.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            Chips.Fill(TakerChips, StockService.Recent(records, r => r.Kind == RecordKind.Out, r => r.Borrower), v => Pick(TakerBox, v),
                caption: "最近：", small: true);
            Chips.Fill(PurposeChips, StockService.Recent(records, r => r.Kind == RecordKind.Out, r => r.Purpose), v => Pick(PurposeBox, v),
                caption: "最近：", small: true);
            OpenSlipCheck.IsChecked = openSlip;
            DateBox.DateChanged += UpdateSlipNo;
            UpdateSlipNo();
            Loaded += (_, _) => TakerBox.Focus();
        }

        /// <param name="first">先放進品項的物料（主畫面選取的那項）；null 表示從空白開始。</param>
        /// <param name="openSlip">「出料後開啟出貨單」預設要不要勾。</param>
        public static IssueInput? Ask(Window owner, IReadOnlyList<MaterialItem> items, IReadOnlyList<string> categories,
            IReadOnlyList<StockRecord> records, MaterialItem? first, bool openSlip)
        {
            var w = new IssueWindow(items, categories, records, first, openSlip) { Owner = owner };
            return w.ShowDialog() == true ? w._result : null;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            WindowTheme.ApplyTitleBar(this, "CardBrush");
        }

        private void UpdateSlipNo()
        {
            SlipNoText.Text = DateBox.Date is { } d ? StockService.NextSlipNo(_records, d) : "（日期看不懂）";
            if (ErrorText != null) ErrorText.Visibility = Visibility.Collapsed;
        }

        private static void Pick(TextBox box, string value)
        {
            box.Text = value;
            box.Focus();
            box.CaretIndex = box.Text.Length;
        }

        private void Field_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (ErrorText != null) ErrorText.Visibility = Visibility.Collapsed;
        }

        // ---------- 加入物料 ----------

        // 開啟選料視窗，勾選的物料依序加進出料清單（已在清單裡的不會重複）
        private void AddButton_Click(object sender, RoutedEventArgs e)
        {
            var picked = PickItemsWindow.Ask(this, _items, _categories, _lines.Select(l => l.Item));
            foreach (var item in picked) AddLine(item);
        }

        /// <summary>加入一項；已經在清單裡的就把數量加 1（不超過庫存）。</summary>
        private void AddLine(MaterialItem item)
        {
            if (_lines.FirstOrDefault(l => l.Item == item) is { } existing)
            {
                if (QuantityText.TryParse(existing.QuantityText, out var q))
                    existing.QuantityText = QuantityText.Format(Math.Min(item.Quantity, q + 1));
                return;
            }
            // 預設 1；庫存不到 1（例如剩 0.5 卷）就預設全部
            _lines.Add(new LineRow(item, QuantityText.Format(Math.Min(1, item.Quantity))));
        }

        private static LineRow? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as LineRow;

        private static void Step(object sender, decimal delta)
        {
            if (RowOf(sender) is { } row && QuantityText.TryParse(row.QuantityText, out var q))
                row.QuantityText = QuantityText.Format(QuantityText.Adjust(q, delta, row.Item.Quantity));
        }

        // 手動打的數量超過庫存時，直接改成庫存上限
        private void LineQty_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (sender is not TextBox box || box.DataContext is not LineRow row) return;
            if (ErrorText != null) ErrorText.Visibility = Visibility.Collapsed;
            if (!QuantityText.TryParse(box.Text, out var q) || q <= row.Item.Quantity) return;
            box.Text = QuantityText.Format(row.Item.Quantity);
            box.CaretIndex = box.Text.Length;
            ShowError($"「{row.Item.Name}」庫存只有 {row.Item.QuantityDisplay}，數量最多只能填到 {QuantityText.Format(row.Item.Quantity)}。");
        }

        private void LinePlus_Click(object sender, RoutedEventArgs e) => Step(sender, 1);

        private void LineMinus_Click(object sender, RoutedEventArgs e) => Step(sender, -1);

        private void RemoveLine_Click(object sender, RoutedEventArgs e)
        {
            if (RowOf(sender) is { } row) _lines.Remove(row);
        }

        // ---------- 確定 ----------

        private void ShowError(string message, Control? focus = null)
        {
            ErrorText.Text = message;
            ErrorText.Visibility = Visibility.Visible;
            if (focus == null) return;
            focus.Focus();
            if (focus is TextBox t) t.SelectAll();
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            if (DateBox.Date is not { } date)
            {
                ShowError("出料日期看不懂，請輸入例如 2026/12/10。");
                DateBox.FocusBox();
                return;
            }
            if (date > DateTime.Today)
            {
                ShowError("出料日期不能晚於今天。");
                DateBox.FocusBox();
                return;
            }

            var lines = new List<IssueLine>();
            foreach (var row in _lines)
            {
                if (!QuantityText.TryParse(row.QuantityText, out var q))
                {
                    ShowError($"「{row.Item.Name}」的數量看不懂，請輸入正數（可以有小數，例如 0.5）。");
                    return;
                }
                lines.Add(new IssueLine(row.Item, q));
            }

            var (error, index) = StockService.CheckIssue(lines, TakerBox.Text, PurposeBox.Text);
            var name = index >= 0 ? lines[index].Item.Name : "";
            switch (error)
            {
                case StockError.NoLines: ShowError("請按「選擇物料…」勾選要出料的東西。"); return;
                case StockError.TakerRequired: ShowError("請寫上是誰拿走的（領料人）。", TakerBox); return;
                case StockError.PurposeRequired: ShowError("請寫上拿去用在哪裡。", PurposeBox); return;
                case StockError.TextTooLong: ShowError($"領料人和用途最多 {StockService.MaxTextLength} 個字。"); return;
                case StockError.QuantityNotPositive: ShowError($"「{name}」的數量要大於 0。"); return;
                case StockError.NotEnoughStock: ShowError($"「{name}」庫存只有 {lines[index].Item.QuantityDisplay}，不夠出這麼多。"); return;
            }

            _result = new IssueInput(date, CategoryService.Normalize(TakerBox.Text), CategoryService.Normalize(PurposeBox.Text),
                lines, OpenSlipCheck.IsChecked == true);
            DialogResult = true;
        }
    }
}
