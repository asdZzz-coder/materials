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

    /// <summary>出料；也用來修改已經開好的出貨單（單號不變，數量上限 = 庫存 + 這張單原本拿走的）。</summary>
    public partial class IssueWindow : Window
    {
        /// <summary>出料品項的一行（數量先以文字保存，按「出料」時才檢查）。</summary>
        private sealed class LineRow : INotifyPropertyChanged
        {
            private readonly decimal? _original;
            private readonly bool _deleted;
            private string _quantityText;

            /// <param name="original">修改出貨單時，這張單原本拿走的數量；null 表示不是修改，或是新加的品項。</param>
            /// <param name="deleted">物料已經從清單刪掉。</param>
            public LineRow(MaterialItem item, string quantityText, decimal? original = null, bool deleted = false)
            {
                Item = item;
                _original = original;
                _deleted = deleted;
                _quantityText = quantityText;
            }

            public MaterialItem Item { get; }
            public string Display => StockService.ItemDisplay(Item.Name, Item.Spec);
            public string Unit => Item.Unit;

            /// <summary>最多可以填多少。</summary>
            public decimal Limit => Item.Quantity + (_original ?? 0);

            /// <summary>數量已經填到上限。</summary>
            public bool AtLimit => materials.Services.QuantityText.TryParse(_quantityText, out var q) && q >= Limit;
            public bool CanIncrease => !AtLimit;
            public string StockDisplay => (_deleted ? "物料已從清單刪除，修改不影響庫存" : LimitReason) + (AtLimit ? "（已到上限）" : "");

            /// <summary>上限怎麼來的，例如「庫存 3 包」「庫存 3 包 ＋ 這張單原本的 2」。</summary>
            public string LimitReason => $"庫存 {Item.QuantityDisplay}" +
                (_original is { } o ? $" ＋ 這張單原本的 {materials.Services.QuantityText.Format(o)}" : "");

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
        private readonly string? _editingNo; // 修改中的出貨單號；null 表示新的出料
        private readonly List<IssueLine> _original = []; // 修改前的品項
        private IssueInput? _result;

        private IssueWindow(IReadOnlyList<MaterialItem> items, IReadOnlyList<string> categories, IReadOnlyList<StockRecord> records,
            MaterialItem? first, bool openSlip, string? editingNo = null)
        {
            InitializeComponent();
            _editingNo = editingNo;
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
            if (editingNo != null) LoadSlip(editingNo);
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

        /// <summary>修改已經開好的出貨單；按「儲存修改」時回傳新的內容（還沒套用），取消則回傳 null。</summary>
        public static IssueInput? Edit(Window owner, IReadOnlyList<MaterialItem> items, IReadOnlyList<string> categories,
            IReadOnlyList<StockRecord> records, string slipNo)
        {
            var w = new IssueWindow(items, categories, records, null, openSlip: false, slipNo) { Owner = owner };
            return w.ShowDialog() == true ? w._result : null;
        }

        private void LoadSlip(string slipNo)
        {
            if (StockService.Slip(_records, slipNo) is not { } slip) return;
            Title = $"修改出貨單 {slipNo}";
            SlipNoLabel.Text = "出貨單號（不變）";
            OkIcon.Text = "\uE74E";
            OkText.Text = "儲存修改";
            OpenSlipCheck.Content = "儲存後開啟出貨單（可以列印）";
            EditHint.Visibility = Visibility.Visible;
            DateBox.SetDate(slip.Date);
            TakerBox.Text = slip.Taker;
            PurposeBox.Text = slip.Purpose;
            _original.AddRange(StockService.SlipLines(_records, _items, slipNo));
            foreach (var line in _original) _lines.Add(RowFor(line.Item, line.Quantity));
        }

        private LineRow RowFor(MaterialItem item, decimal quantity) =>
            new(item, QuantityText.Format(quantity), _original.FirstOrDefault(l => l.Item == item)?.Quantity, deleted: !_items.Contains(item));

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            WindowTheme.ApplyTitleBar(this, "CardBrush");
        }

        private void UpdateSlipNo()
        {
            SlipNoText.Text = _editingNo ?? (DateBox.Date is { } d ? StockService.NextSlipNo(_records, d) : "（日期看不懂）");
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
                    existing.QuantityText = QuantityText.Format(Math.Min(existing.Limit, q + 1));
                return;
            }
            // 預設 1；庫存不到 1（例如剩 0.5 卷）就預設全部
            _lines.Add(RowFor(item, Math.Min(1, item.Quantity)));
        }

        private static LineRow? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as LineRow;

        private static void Step(object sender, decimal delta)
        {
            if (RowOf(sender) is { } row && QuantityText.TryParse(row.QuantityText, out var q))
                row.QuantityText = QuantityText.Format(QuantityText.Adjust(q, delta, row.Limit));
        }

        // 手動打的數量超過庫存時，直接改成庫存上限
        private void LineQty_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (sender is not TextBox box || box.DataContext is not LineRow row) return;
            if (ErrorText != null) ErrorText.Visibility = Visibility.Collapsed;
            if (!QuantityText.TryParse(box.Text, out var q) || q <= row.Limit) return;
            box.Text = QuantityText.Format(row.Limit);
            box.CaretIndex = box.Text.Length;
            ShowError(_editingNo == null
                ? $"「{row.Item.Name}」庫存只有 {row.Item.QuantityDisplay}，數量最多只能填到 {QuantityText.Format(row.Limit)}。"
                : $"「{row.Item.Name}」數量最多只能填到 {QuantityText.Format(row.Limit)}（{row.LimitReason}）。");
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

            var (error, index) = _editingNo == null
                ? StockService.CheckIssue(lines, TakerBox.Text, PurposeBox.Text)
                : StockService.CheckEditSlip(_records, _items, _editingNo, lines, TakerBox.Text, PurposeBox.Text);
            var name = index >= 0 ? lines[index].Item.Name : "";
            switch (error)
            {
                case StockError.NoLines:
                    ShowError(_editingNo == null ? "請按「選擇物料…」勾選要出料的東西。" : "至少要留一項；整張都不要的話，請在「出入紀錄」刪除這張出貨單。");
                    return;
                case StockError.TakerRequired: ShowError("請寫上是誰拿走的（領料人）。", TakerBox); return;
                case StockError.PurposeRequired: ShowError("請寫上拿去用在哪裡。", PurposeBox); return;
                case StockError.TextTooLong: ShowError($"領料人和用途最多 {StockService.MaxTextLength} 個字。"); return;
                case StockError.QuantityNotPositive: ShowError($"「{name}」的數量要大於 0。"); return;
                case StockError.NotEnoughStock: ShowError($"「{name}」庫存只有 {lines[index].Item.QuantityDisplay}，不夠出這麼多。"); return;
                case StockError.TooMuchStock: ShowError($"加回庫存後會超過數量上限 {QuantityText.Format(QuantityText.Max)}。"); return;
            }

            _result = new IssueInput(date, CategoryService.Normalize(TakerBox.Text), CategoryService.Normalize(PurposeBox.Text),
                lines, OpenSlipCheck.IsChecked == true);
            DialogResult = true;
        }
    }
}
