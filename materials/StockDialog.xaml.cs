using System.Windows;
using System.Windows.Controls;
using materials.Models;
using materials.Services;

namespace materials
{
    /// <summary>入庫 / 借出 對話框填的內容。Due 是借出的預計歸還日期（沒填為 null）。</summary>
    public record StockInput(decimal Quantity, string Purpose, string Borrower, DateTime Date, DateTime? Due);

    public partial class StockDialog : Window
    {
        private readonly RecordKind _kind;
        private readonly MaterialItem _item;
        private StockInput? _result;

        private StockDialog(RecordKind kind, MaterialItem item, IReadOnlyList<string> recentPurposes, IReadOnlyList<string> recentBorrowers)
        {
            InitializeComponent();
            _kind = kind;
            _item = item;
            var name = StockService.KindName(kind);
            var unit = item.Unit.Trim();
            Title = $"{name}物料";
            ItemText.Text = StockService.ItemDisplay(item.Name, item.Spec);
            ItemText.ToolTip = ItemText.Text;
            StockText.Text = $"目前庫存 {item.QuantityDisplay}" + (item.HasLent ? $" · {item.LentDisplay}" : "");
            KindText.Text = name;
            var (soft, strong) = StockStyles.Brushes(kind);
            KindBadge.SetResourceReference(Border.BackgroundProperty, soft);
            KindText.SetResourceReference(TextBlock.ForegroundProperty, strong);
            QtyLabel.Text = unit.Length > 0 ? $"{name}數量（{unit}）*" : $"{name}數量 *";
            PurposeLabel.Text = kind switch
            {
                RecordKind.Out => "用在哪裡 *",
                RecordKind.Lend => "用途（選填）",
                _ => "說明（選填，例如：採購、其他部門給的）",
            };
            BorrowerPanel.Visibility = kind == RecordKind.Lend ? Visibility.Visible : Visibility.Collapsed;
            DateLabel.Text = $"{name}日期 *";
            DuePanel.Visibility = kind == RecordKind.Lend ? Visibility.Visible : Visibility.Collapsed;
            DueBox.Clear();
            DueBox.Placeholder = "不確定可以不填";
            DueBox.DateChanged += () => ErrorText.Visibility = Visibility.Collapsed;
            DateBox.DateChanged += () => ErrorText.Visibility = Visibility.Collapsed;
            // 預計歸還的快速選項，從借出日期往後算
            Chips.Fill(DueChips, DueOptions.Select(o => o.Label), label =>
            {
                var from = DateBox.Date ?? DateTime.Today;
                DueBox.SetDate(DueOptions.First(o => o.Label == label).From(from));
            }, small: true);
            OkButton.Content = name;

            // 預設 1；要拿走的東西庫存不到 1（例如剩 0.5 卷）就預設全部
            bool removes = !StockService.Adds(kind);
            QtyBox.Text = removes && item.Quantity < 1 ? QuantityText.Format(item.Quantity) : "1";

            Chips.Fill(PurposeChips, recentPurposes, v => Pick(PurposeBox, v), caption: "最近：", small: true);
            Chips.Fill(BorrowerChips, recentBorrowers, v => Pick(BorrowerBox, v), caption: "最近：", small: true);
            UpdatePreview();
            Loaded += (_, _) => { QtyBox.Focus(); QtyBox.SelectAll(); };
        }

        private static readonly (string Label, Func<DateTime, DateTime> From)[] DueOptions =
        [
            ("明天", d => d.AddDays(1)),
            ("一週後", d => d.AddDays(7)),
            ("兩週後", d => d.AddDays(14)),
            ("一個月後", d => d.AddMonths(1)),
        ];

        /// <summary>顯示對話框；按確定且通過檢查時回傳填的內容，取消則回傳 null。</summary>
        public static StockInput? Ask(Window owner, RecordKind kind, MaterialItem item,
            IReadOnlyList<string> recentPurposes, IReadOnlyList<string> recentBorrowers)
        {
            var dlg = new StockDialog(kind, item, recentPurposes, recentBorrowers) { Owner = owner };
            return dlg.ShowDialog() == true ? dlg._result : null;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            WindowTheme.ApplyTitleBar(this, "CardBrush");
        }

        private static void Pick(TextBox box, string value)
        {
            box.Text = value;
            box.Focus();
            box.CaretIndex = box.Text.Length;
        }

        /// <summary>借出這類會扣庫存的動作，數量最多到目前庫存；入庫沒有上限。</summary>
        private decimal Limit => StockService.Adds(_kind) ? QuantityText.Max : _item.Quantity;

        private void Step(decimal delta)
        {
            if (QuantityText.TryParse(QtyBox.Text, out var q))
                QtyBox.Text = QuantityText.Format(QuantityText.Adjust(q, delta, Limit));
        }

        private void QtyPlus_Click(object sender, RoutedEventArgs e) => Step(1);

        private void QtyMinus_Click(object sender, RoutedEventArgs e) => Step(-1);

        private void Field_TextChanged(object sender, TextChangedEventArgs e)
        {
            ErrorText.Visibility = Visibility.Collapsed;
            if (sender != QtyBox || _item is null) return; // InitializeComponent 期間 _item 還沒設定
            bool parsed = QuantityText.TryParse(QtyBox.Text, out var q);
            if (parsed && q > Limit)
            {
                // 手動打的數量超過庫存時，直接改成庫存上限
                QtyBox.Text = QuantityText.Format(Limit);
                QtyBox.CaretIndex = QtyBox.Text.Length;
                ErrorText.Text = $"目前庫存只有 {_item.QuantityDisplay}，{StockService.KindName(_kind)}數量最多只能填到 {QuantityText.Format(Limit)}。";
                ErrorText.Visibility = Visibility.Visible;
                return;
            }
            if (QtyPlusButton != null) QtyPlusButton.IsEnabled = !(parsed && q >= Limit);
            UpdatePreview();
        }

        /// <summary>數量下方預告做完之後的庫存，例如「借出後庫存 10 包」。</summary>
        private void UpdatePreview()
        {
            if (PreviewText == null) return; // InitializeComponent 期間就會觸發 TextChanged
            if (!QuantityText.TryParse(QtyBox.Text, out var q) || q <= 0) { PreviewText.Text = ""; return; }
            bool adds = StockService.Adds(_kind);
            if (!adds && q > _item.Quantity)
            {
                PreviewText.Text = $"超過目前庫存（{_item.QuantityDisplay}）";
                return;
            }
            var after = QuantityText.Adjust(_item.Quantity, adds ? q : -q);
            PreviewText.Text = $"{StockService.KindName(_kind)}後庫存 {(QuantityText.Format(after) + " " + _item.Unit.Trim()).Trim()}";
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
            if (!QuantityText.TryParse(QtyBox.Text, out var qty))
            {
                ShowError("數量請輸入正數（可以有小數，例如 0.5）。", QtyBox);
                return;
            }
            var name = StockService.KindName(_kind);
            switch (StockService.Check(_kind, _item.Quantity, qty, PurposeBox.Text, BorrowerBox.Text))
            {
                case StockError.QuantityNotPositive: ShowError("請輸入大於 0 的數量。", QtyBox); return;
                case StockError.NotEnoughStock: ShowError($"目前庫存只有 {_item.QuantityDisplay}，不夠{name}這麼多。", QtyBox); return;
                case StockError.TooMuchStock: ShowError("數量太大了。", QtyBox); return;
                case StockError.PurposeRequired: ShowError("請寫上拿去用在哪裡。", PurposeBox); return;
                case StockError.BorrowerRequired: ShowError("請寫上借給誰。", BorrowerBox); return;
                case StockError.TextTooLong: ShowError($"文字最多 {StockService.MaxTextLength} 個字。", PurposeBox); return;
            }
            if (DateBox.Date is not { } date)
            {
                ShowError($"{name}日期看不懂，請輸入例如 2026/12/10。", QtyBox);
                DateBox.FocusBox();
                return;
            }
            if (date > DateTime.Today)
            {
                ShowError($"{name}日期不能晚於今天。", QtyBox);
                DateBox.FocusBox();
                return;
            }
            DateTime? due = null;
            if (_kind == RecordKind.Lend && !DueBox.IsEmpty)
            {
                if (DueBox.Date is not { } d)
                {
                    ShowError("預計歸還日期看不懂，請輸入例如 2026/12/20，或清空不填。", QtyBox);
                    DueBox.FocusBox();
                    return;
                }
                if (d < date)
                {
                    ShowError("預計歸還日期不能早於借出日期。", QtyBox);
                    DueBox.FocusBox();
                    return;
                }
                due = d;
            }
            _result = new StockInput(qty, CategoryService.Normalize(PurposeBox.Text), CategoryService.Normalize(BorrowerBox.Text), date, due);
            DialogResult = true;
        }
    }

    /// <summary>四種動作的代表色：入庫、歸還綠色，出料主色，借出琥珀色。</summary>
    internal static class StockStyles
    {
        public static (string Soft, string Strong) Brushes(RecordKind kind) => kind switch
        {
            RecordKind.In or RecordKind.Return => ("SuccessSoftBrush", "SuccessBrush"),
            RecordKind.Lend => ("WarnSoftBrush", "WarnBrush"),
            _ => ("AccentSoftBrush", "AccentBrush"),
        };
    }
}
