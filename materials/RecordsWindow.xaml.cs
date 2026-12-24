using System.Windows;
using System.Windows.Controls;
using materials.Models;
using materials.Services;

namespace materials
{
    public partial class RecordsWindow : Window
    {
        /// <summary>「動作」下拉選單的選項；Kind 為 null 表示全部。</summary>
        private record KindOption(RecordKind? Kind, string Display)
        {
            public override string ToString() => Display;
        }

        private readonly IReadOnlyList<StockRecord> _records;
        private readonly IReadOnlyList<Loan> _loans;
        private readonly Func<Loan, bool> _returnLoan;
        private readonly Action<string> _printSlip;
        private readonly Func<string, bool> _editSlip;
        private readonly Func<string, bool> _deleteSlip;
        private MaterialItem? _item; // 只看這項物料；null 表示全部
        private bool _loansTab;

        private RecordsWindow(IReadOnlyList<StockRecord> records, IReadOnlyList<Loan> loans, MaterialItem? item, bool loansTab,
            Func<Loan, bool> returnLoan, Action<string> printSlip, Func<string, bool> editSlip, Func<string, bool> deleteSlip)
        {
            InitializeComponent();
            _records = records;
            _loans = loans;
            _item = item;
            _returnLoan = returnLoan;
            _printSlip = printSlip;
            _editSlip = editSlip;
            _deleteSlip = deleteSlip;
            KindFilter.ItemsSource = new[] { new KindOption(null, "全部動作") }
                .Concat(Enum.GetValues<RecordKind>().Select(k => new KindOption(k, StockService.KindName(k)))).ToList();
            KindFilter.SelectedIndex = 0;
            UpdateItemFilter();
            ShowTab(loansTab);
        }

        /// <param name="records">出入紀錄（與主視窗共用同一份清單，歸還後重新整理就看得到新紀錄）。</param>
        /// <param name="item">只看這項物料；null 表示全部。</param>
        /// <param name="returnLoan">處理歸還（開歸還對話框並存檔）；有歸還時回傳 true。</param>
        /// <param name="printSlip">開啟某張出貨單（依單號）的預覽，可列印。</param>
        /// <param name="editSlip">修改某張出貨單（依單號）並調整庫存；有修改時回傳 true。</param>
        /// <param name="deleteSlip">刪除某張出貨單（依單號）並把數量加回庫存；有刪除時回傳 true。</param>
        public static void Open(Window owner, IReadOnlyList<StockRecord> records, IReadOnlyList<Loan> loans, MaterialItem? item,
            bool loansTab, Func<Loan, bool> returnLoan, Action<string> printSlip, Func<string, bool> editSlip, Func<string, bool> deleteSlip)
        {
            new RecordsWindow(records, loans, item, loansTab, returnLoan, printSlip, editSlip, deleteSlip) { Owner = owner }.ShowDialog();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            WindowTheme.ApplyTitleBar(this);
        }

        private void ShowTab(bool loans)
        {
            _loansTab = loans;
            LoansPage.Visibility = loans ? Visibility.Visible : Visibility.Collapsed;
            RecordsPage.Visibility = loans ? Visibility.Collapsed : Visibility.Visible;
            KindFilter.Visibility = loans ? Visibility.Collapsed : Visibility.Visible;
            foreach (var (tab, selected) in new[] { (LoansTab, loans), (RecordsTab, !loans) })
            {
                if (selected)
                {
                    tab.SetResourceReference(BackgroundProperty, "AccentSoftBrush");
                    tab.SetResourceReference(ForegroundProperty, "AccentBrush");
                }
                else
                {
                    tab.Background = System.Windows.Media.Brushes.Transparent;
                    tab.SetResourceReference(ForegroundProperty, "TextBrush");
                }
            }
            Refresh();
        }

        private void LoansTab_Click(object sender, RoutedEventArgs e) => ShowTab(true);

        private void RecordsTab_Click(object sender, RoutedEventArgs e) => ShowTab(false);

        private void UpdateItemFilter()
        {
            ItemFilterButton.Visibility = _item == null ? Visibility.Collapsed : Visibility.Visible;
            if (_item != null) ItemFilterText.Text = "只看：" + _item.Name;
        }

        private void ItemFilter_Click(object sender, RoutedEventArgs e)
        {
            _item = null;
            UpdateItemFilter();
            Refresh();
        }

        private void Filter_Changed(object sender, EventArgs e)
        {
            if (IsInitialized) Refresh();
        }

        private bool ItemMatches(IItemRef r) => _item == null || r.ItemId == _item.Id;

        private bool TextMatches(string keyword, params string[] fields) =>
            keyword.Length == 0 || fields.Any(f => f.Contains(keyword, StringComparison.OrdinalIgnoreCase));

        private void Refresh()
        {
            if (LoanList == null || RecordList == null) return;
            var keyword = SearchBox.Text.Trim();

            var open = _loans.Where(l => l.IsOpen && ItemMatches(l)).ToList();
            // 已逾期的排最前面，其次是預計歸還日近的，沒填預計日期的照借出先後排在後面
            var loans = open.Where(l => TextMatches(keyword, l.ItemName, l.ItemSpec, l.Borrower, l.Purpose))
                            .OrderBy(l => l.DueDate ?? DateTime.MaxValue).ThenBy(l => l.LentAt).ToList();
            LoanList.ItemsSource = loans;
            int overdue = open.Count(l => l.IsOverdue);
            LoansTabText.Text = open.Count > 0 ? $"借出中 {open.Count}" + (overdue > 0 ? $"（逾期 {overdue}）" : "") : "借出中";
            LoansEmpty.Visibility = loans.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            LoansEmpty.Text = open.Count == 0 ? "目前沒有借出未還的物料" : "沒有符合的借出";

            // 先整理成單據再篩選：一張出貨單只要有一項符合就整張列出，不會只剩部分品項
            var kind = (KindFilter.SelectedItem as KindOption)?.Kind;
            var expanded = (RecordList.ItemsSource as IEnumerable<RecordDoc>)?.Where(d => d.IsExpanded).Select(d => d.Lines[0].Id).ToHashSet() ?? [];
            var all = StockService.Documents(_records).Where(d => d.Lines.Any(ItemMatches)).ToList();
            var docs = all.Where(d => (kind == null || d.Kind == kind) &&
                                      (TextMatches(keyword, d.SlipNo) ||
                                       d.Lines.Any(r => TextMatches(keyword, r.ItemName, r.ItemSpec, r.Borrower, r.Purpose))))
                          .ToList();
            foreach (var d in docs) d.IsExpanded = expanded.Contains(d.Lines[0].Id);
            RecordList.ItemsSource = docs;
            RecordsEmpty.Visibility = docs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            RecordsEmpty.Text = all.Count == 0 ? "還沒有出入紀錄\n在主畫面選取物料後，按「入庫」「出料」「借出」「歸還」就會記在這裡" : "沒有符合的單據";

            SummaryText.Text = _loansTab
                ? $"共 {loans.Count} 筆借出未還" + (overdue > 0 ? $"，其中 {overdue} 筆已過預計歸還日" : "")
                : docs.Count == all.Count ? $"共 {all.Count} 張單據" : $"符合 {docs.Count} 張（共 {all.Count} 張單據）";
        }

        private void ReturnLoan_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: Loan loan } && _returnLoan(loan))
                Refresh();
        }

        private void PrintSlip_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: RecordDoc { HasSlip: true } doc })
                _printSlip(doc.SlipNo);
        }

        private void EditSlip_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: RecordDoc { HasSlip: true } doc } && _editSlip(doc.SlipNo)) Refresh();
        }

        private void DeleteSlip_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: RecordDoc { HasSlip: true } doc } && _deleteSlip(doc.SlipNo)) Refresh();
        }

        private void ToggleDoc_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: RecordDoc doc }) doc.IsExpanded = !doc.IsExpanded;
        }
    }
}
