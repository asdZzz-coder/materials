using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using materials.Models;
using materials.Services;

namespace materials
{
    /// <summary>
    /// 另外開的出貨單清單：新增、編輯、列印、複製、刪除。
    /// 資料存在 slips.json，跟物料資料（materials.json）分開，不扣庫存、不記到出入紀錄。
    /// </summary>
    public partial class ManualSlipsWindow : Window
    {
        private readonly ManualSlipData _data;
        private readonly Func<IReadOnlyList<string>> _sharedUnits;
        private readonly Action<IEnumerable<string>> _unitsUsed;
        private List<ManualSlip> _slips => _data.Slips;
        private readonly Action<Window, IssueSlip> _preview;

        private ManualSlipsWindow(ManualSlipData data, Func<IReadOnlyList<string>> sharedUnits, Action<IEnumerable<string>> unitsUsed,
            Action<Window, IssueSlip> preview)
        {
            InitializeComponent();
            _data = data;
            _sharedUnits = sharedUnits;
            _unitsUsed = unitsUsed;
            _preview = preview;
            Refresh();
        }

        /// <param name="preview">開啟出貨單預覽（可列印；抬頭和出料的出貨單共用）。</param>
        /// <param name="sharedUnits">物料和出貨單共用的單位清單（主畫面的預設單位）。</param>
        /// <param name="unitsUsed">出貨單存檔時用到的單位，交給主畫面同步到共用清單。</param>
        public static void Open(Window owner, Func<IReadOnlyList<string>> sharedUnits, Action<IEnumerable<string>> unitsUsed,
            Action<Window, IssueSlip> preview)
        {
            ManualSlipData data;
            try
            {
                data = ManualSlipService.Load();
            }
            catch (Exception ex)
            {
                MessageBox.Show(owner, $"讀取出貨單失敗：{ex.Message}", "出貨單", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            new ManualSlipsWindow(data, sharedUnits, unitsUsed, preview) { Owner = owner }.ShowDialog();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            WindowTheme.ApplyTitleBar(this);
        }

        private void Refresh(ManualSlip? select = null)
        {
            var shown = ManualSlipService.Search(_slips, SearchBox.Text);
            SlipList.ItemsSource = shown;
            EmptyText.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyText.Text = _slips.Count == 0
                ? "還沒有出貨單\n按左上「新增出貨單」開一張，品項自己填，不會扣庫存"
                : "沒有符合的出貨單";
            SummaryText.Text = shown.Count == _slips.Count ? $"共 {_slips.Count} 張出貨單" : $"符合 {shown.Count} 張（共 {_slips.Count} 張出貨單）";
            if (select != null && shown.Contains(select))
            {
                SlipList.SelectedItem = select;
                SlipList.ScrollIntoView(select);
            }
        }

        private bool Persist()
        {
            try
            {
                ManualSlipService.Save(_data);
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"儲存失敗，出貨單尚未寫入硬碟：{ex.Message}", "出貨單", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        private void Search_Changed(object sender, TextChangedEventArgs e)
        {
            if (IsInitialized) Refresh();
        }

        private static ManualSlip? SlipOf(object sender) => (sender as FrameworkElement)?.DataContext as ManualSlip;

        /// <summary>開編輯視窗；存好後寫檔，需要的話接著開預覽。</summary>
        private void EditSlip(ManualSlip? editing, ManualSlip? template = null)
        {
            var (used, presets) = ManualSlipService.UnitChoices(_data.Units ?? [], _sharedUnits());
            if (ManualSlipEditWindow.Ask(this, _slips, used, presets, editing, template) is not { } result) return;
            if (!_slips.Contains(result.Slip)) _slips.Add(result.Slip);
            _data.Units = ManualSlipService.RememberUnits(_data.Units ?? [], result.Slip.Lines);
            Persist();
            _unitsUsed(result.Slip.Lines.Select(l => l.Unit));
            if (SearchBox.Text.Length > 0 && !ManualSlipService.Search([result.Slip], SearchBox.Text).Any())
                SearchBox.Clear(); // 存好的這張不在目前的搜尋結果裡：清掉搜尋，讓人看得到它
            Refresh(result.Slip);
            if (result.Preview) _preview(this, result.Slip.ToSlip());
        }

        private void New_Click(object sender, RoutedEventArgs e) => EditSlip(null);

        private void Logos_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                LogosWindow.Open(this, LogoService.Load());
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"讀取 LOGO 清單失敗：{ex.Message}", "LOGO", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void Edit_Click(object sender, RoutedEventArgs e)
        {
            if (SlipOf(sender) is { } slip) EditSlip(slip);
        }

        private void Print_Click(object sender, RoutedEventArgs e)
        {
            if (SlipOf(sender) is { } slip) _preview(this, slip.ToSlip());
        }

        private void Copy_Click(object sender, RoutedEventArgs e)
        {
            if (SlipOf(sender) is { } slip) EditSlip(null, ManualSlipService.CopyOf(slip, _slips, DateTime.Today));
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            if (SlipOf(sender) is not { } slip) return;
            var answer = MessageBox.Show(this, $"確定要刪除「{slip.Title}」嗎？刪除後無法復原。", "刪除出貨單",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return;
            _slips.Remove(slip);
            Persist();
            Refresh();
        }

        // 在某一張上按兩下 = 編輯（按在按鈕上的不算）
        private void SlipList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            for (var d = e.OriginalSource as DependencyObject; d != null && d != SlipList;
                 d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            {
                if (d is ButtonBase) return;
                if (d is ListBoxItem { DataContext: ManualSlip slip })
                {
                    EditSlip(slip);
                    return;
                }
            }
        }
    }
}
