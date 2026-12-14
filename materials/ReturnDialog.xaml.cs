using System.Windows;
using System.Windows.Controls;
using materials.Models;
using materials.Services;

namespace materials
{
    /// <summary>歸還對話框填的內容。</summary>
    public record ReturnInput(Loan Loan, decimal Quantity, string Note, DateTime Date);

    public partial class ReturnDialog : Window
    {
        private ReturnInput? _result;

        private ReturnDialog(IReadOnlyList<Loan> loans, Loan? selected)
        {
            InitializeComponent();
            LoanList.ItemsSource = loans;
            LoanList.SelectedItem = selected ?? (loans.Count == 1 ? loans[0] : null);
            UpdateQuantity();
            Loaded += (_, _) =>
            {
                if (Selected == null) { LoanList.Focus(); return; }
                LoanList.ScrollIntoView(Selected);
                QtyBox.Focus();
                QtyBox.SelectAll();
            };
        }

        /// <param name="loans">還沒還清的借出單。</param>
        /// <param name="selected">預先選好的一筆；null 時只有一筆就自動選它。</param>
        public static ReturnInput? Ask(Window owner, IReadOnlyList<Loan> loans, Loan? selected = null)
        {
            var dlg = new ReturnDialog(loans, selected) { Owner = owner };
            return dlg.ShowDialog() == true ? dlg._result : null;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            WindowTheme.ApplyTitleBar(this, "CardBrush");
        }

        private Loan? Selected => LoanList.SelectedItem as Loan;

        /// <summary>選了哪一筆，數量就預設為那筆還沒還的全部。</summary>
        private void UpdateQuantity()
        {
            var loan = Selected;
            QtyLabel.Text = loan != null && loan.Unit.Trim().Length > 0 ? $"歸還數量（{loan.Unit.Trim()}）*" : "歸還數量 *";
            QtyBox.Text = loan == null ? "" : QuantityText.Format(loan.Outstanding);
        }

        private void LoanList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateQuantity();

        /// <summary>歸還數量最多到選到那筆的未還數量；還沒選就先不限制（按確定時會再檢查）。</summary>
        private decimal Limit => Selected?.Outstanding ?? QuantityText.Max;

        private void Step(decimal delta)
        {
            if (QuantityText.TryParse(QtyBox.Text, out var q))
                QtyBox.Text = QuantityText.Format(QuantityText.Adjust(q, delta, Limit));
        }

        private void QtyPlus_Click(object sender, RoutedEventArgs e) => Step(1);

        private void QtyMinus_Click(object sender, RoutedEventArgs e) => Step(-1);

        private void Field_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (ErrorText == null) return;
            ErrorText.Visibility = Visibility.Collapsed;
            if (sender == QtyBox)
            {
                bool parsed = QuantityText.TryParse(QtyBox.Text, out var q);
                if (parsed && q > Limit && Selected is { } loan)
                {
                    // 手動打的數量超過未還數量時，直接改成未還數量
                    QtyBox.Text = QuantityText.Format(Limit);
                    QtyBox.CaretIndex = QtyBox.Text.Length;
                    ErrorText.Text = $"這筆只有 {loan.OutstandingDisplay} 未還，歸還數量最多只能填到 {QuantityText.Format(Limit)}。";
                    ErrorText.Visibility = Visibility.Visible;
                    return;
                }
                if (QtyPlusButton != null) QtyPlusButton.IsEnabled = !(parsed && q >= Limit);
            }
            UpdatePreview();
        }

        private void UpdatePreview()
        {
            if (PreviewText == null) return;
            var loan = Selected;
            if (loan == null || !QuantityText.TryParse(QtyBox.Text, out var q) || q <= 0 || q > loan.Outstanding)
            {
                PreviewText.Text = "";
                return;
            }
            var left = loan.Outstanding - q;
            PreviewText.Text = left > 0
                ? $"還完這次後，{loan.Borrower} 還有 {(QuantityText.Format(left) + " " + loan.Unit.Trim()).Trim()} 未還"
                : "這筆借出會全部還清";
        }

        private void ShowError(string message, Control focus)
        {
            ErrorText.Text = message;
            ErrorText.Visibility = Visibility.Visible;
            focus.Focus();
            if (focus is TextBox t) t.SelectAll();
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            if (Selected is not { } loan)
            {
                ShowError("請先在上方選擇要歸還的是哪一筆借出。", LoanList);
                return;
            }
            if (!QuantityText.TryParse(QtyBox.Text, out var qty))
            {
                ShowError("數量請輸入正數（可以有小數，例如 0.5）。", QtyBox);
                return;
            }
            switch (StockService.Check(RecordKind.Return, 0, qty, NoteBox.Text, outstanding: loan.Outstanding))
            {
                case StockError.QuantityNotPositive: ShowError("請輸入大於 0 的數量。", QtyBox); return;
                case StockError.MoreThanOutstanding: ShowError($"這筆只有 {loan.OutstandingDisplay} 未還。", QtyBox); return;
                case StockError.TextTooLong: ShowError($"說明最多 {StockService.MaxTextLength} 個字。", NoteBox); return;
                case StockError.TooMuchStock: ShowError("數量太大了。", QtyBox); return;
            }
            if (DateBox.Date is not { } date || date > DateTime.Today || date < loan.LentAt.Date)
            {
                ShowError(DateBox.Date == null ? "歸還日期看不懂，請輸入例如 2026/12/10。"
                    : DateBox.Date > DateTime.Today ? "歸還日期不能晚於今天。" : $"歸還日期不能早於借出日期（{loan.LentAt:yyyy/MM/dd}）。", QtyBox);
                DateBox.FocusBox();
                return;
            }
            _result = new ReturnInput(loan, qty, CategoryService.Normalize(NoteBox.Text), date);
            DialogResult = true;
        }
    }
}
