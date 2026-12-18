using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using materials.Models;
using materials.Services;

namespace materials
{
    public partial class ManualSlipEditWindow : Window
    {
        /// <summary>品項的一行（全部先以文字保存，按儲存時才檢查）。</summary>
        private sealed class LineRow : INotifyPropertyChanged
        {
            private int _number;

            public string Name { get; set; } = "";
            public string Spec { get; set; } = "";
            public string QuantityText { get; set; } = ManualSlipService.DefaultQuantity;
            public string Unit { get; set; } = "";
            public string Note { get; set; } = "";

            public int Number
            {
                get => _number;
                set { _number = value; OnChanged(); }
            }

            public ManualLineInput ToInput() => new(Name, Spec, QuantityText, Unit, Note);

            public event PropertyChangedEventHandler? PropertyChanged;
            private void OnChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        /// <summary>新的一張先放幾行空白讓人直接填。</summary>
        private const int BlankRows = 5;

        private readonly IReadOnlyList<ManualSlip> _all;
        private readonly IReadOnlyList<string> _usedUnits;
        private readonly IReadOnlyList<string> _presetUnits;
        private readonly ManualSlip? _editing;
        private readonly ObservableCollection<LineRow> _lines = new();
        private string _autoNo = "";
        private bool _ready;
        private bool _dirty;
        private ManualSlip? _result;
        private bool _preview;

        private ManualSlipEditWindow(IReadOnlyList<ManualSlip> all, IReadOnlyList<string> usedUnits, IReadOnlyList<string> presetUnits,
            ManualSlip? editing, ManualSlip? template)
        {
            InitializeComponent();
            _all = all;
            _usedUnits = usedUnits;
            _presetUnits = presetUnits;
            _editing = editing;
            LineList.ItemsSource = _lines;
            _lines.CollectionChanged += (_, _) => Renumber();

            var source = editing ?? template;
            if (source != null)
            {
                Title = editing != null ? $"編輯出貨單 {editing.SlipNo}" : "新增出貨單";
                DateBox.SetDate(source.Date);
                SlipNoBox.Text = source.SlipNo;
                TakerBox.Text = source.Taker;
                PurposeBox.Text = source.Purpose;
                NoteBox.Text = source.Note;
                foreach (var l in source.Lines)
                    _lines.Add(new LineRow
                    {
                        Name = l.Name, Spec = l.Spec, QuantityText = QuantityText.Format(l.Quantity), Unit = l.Unit, Note = l.Note,
                    });
                if (editing == null) _autoNo = source.SlipNo; // 複製出來的：單號仍然跟著日期自動編
            }
            else
            {
                _autoNo = ManualSlipService.NextSlipNo(all, DateTime.Today);
                SlipNoBox.Text = _autoNo;
            }
            while (_lines.Count < BlankRows) _lines.Add(new LineRow());
            Renumber();

            DateBox.DateChanged += DateBox_DateChanged;
            Loaded += (_, _) =>
            {
                _ready = true;
                TakerBox.Focus();
            };
            // 複製出來的新單，還沒存就關掉也要提醒
            _dirty = editing == null && template != null;
        }

        /// <summary>
        /// 新增一張（template 不是 null 時：內容先照著它填，例如「複製」）。回傳存好的單和要不要接著預覽；取消時回傳 null。
        /// usedUnits / presetUnits：單位選單裡的「用過的單位」和「預設單位」。
        /// </summary>
        public static (ManualSlip Slip, bool Preview)? Ask(Window owner, IReadOnlyList<ManualSlip> all,
            IReadOnlyList<string> usedUnits, IReadOnlyList<string> presetUnits, ManualSlip? editing, ManualSlip? template = null)
        {
            var w = new ManualSlipEditWindow(all, usedUnits, presetUnits, editing, template) { Owner = owner };
            return w.ShowDialog() == true && w._result != null ? (w._result, w._preview) : null;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            WindowTheme.ApplyTitleBar(this, "CardBrush");
        }

        // 單號還是自動編的那個時，改日期就跟著重新編號；自己改過單號就不動
        private void DateBox_DateChanged()
        {
            MarkDirty();
            if (DateBox.Date is not { } d || _autoNo.Length == 0 || SlipNoBox.Text.Trim() != _autoNo) return;
            _autoNo = ManualSlipService.NextSlipNo(_all.Where(s => s.Id != _editing?.Id), d);
            SlipNoBox.Text = _autoNo;
        }

        private void MarkDirty()
        {
            if (!_ready) return;
            _dirty = true;
            if (ErrorText != null) ErrorText.Visibility = Visibility.Collapsed;
        }

        private void Field_TextChanged(object sender, TextChangedEventArgs e)
        {
            MarkDirty();
            UpdateCount();
        }

        private void Renumber()
        {
            for (int i = 0; i < _lines.Count; i++) _lines[i].Number = i + 1;
            UpdateCount();
        }

        private void UpdateCount()
        {
            if (LineCountText == null) return;
            int filled = _lines.Count(l => !ManualSlipService.IsBlank(l.ToInput()));
            LineCountText.Text = filled == 0 ? "" : $"已填 {filled} 項";
        }

        // ---------- 單位選單 ----------

        public const double UnitPopupWidth = 280;

        private TextBox? _unitTarget;
        private DateTime _unitPopupClosedAt;

        private void UnitPick_Click(object sender, RoutedEventArgs e)
        {
            // 選單開著時按箭頭：點擊會先把選單關掉，這裡就不要再打開
            if ((DateTime.Now - _unitPopupClosedAt).TotalMilliseconds < 250) return;
            if ((sender as FrameworkElement)?.Parent is not Panel cell || cell.Children.OfType<TextBox>().FirstOrDefault() is not { } box) return;
            _unitTarget = box;
            var current = box.Text.Trim();
            Chips.Fill(UsedUnitChips, _usedUnits, PickUnit, highlighted: current, small: true);
            Chips.Fill(PresetUnitChips, _presetUnits, PickUnit, highlighted: current, small: true);
            UsedUnitsLabel.Visibility = UsedUnitChips.Visibility;
            PresetUnitsLabel.Visibility = PresetUnitChips.Visibility;
            NoUnitsText.Visibility = _usedUnits.Count + _presetUnits.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            UnitPopup.PlacementTarget = cell;
            UnitPopup.HorizontalOffset = cell.ActualWidth - UnitPopupWidth; // 選單右緣對齊單位欄
            UnitPopup.IsOpen = true;
        }

        private void UnitPopup_Closed(object? sender, EventArgs e) => _unitPopupClosedAt = DateTime.Now;

        private void PickUnit(string unit)
        {
            UnitPopup.IsOpen = false;
            if (_unitTarget == null) return;
            _unitTarget.Text = unit;
            _unitTarget.Focus();
            _unitTarget.CaretIndex = _unitTarget.Text.Length;
        }

        // ---------- 品項 ----------

        private void AddLine(bool focus)
        {
            var row = new LineRow();
            _lines.Add(row);
            MarkDirty();
            if (!focus) return;
            // 等畫面產生新的一行後，把游標放到它的品名
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                LineScroller.ScrollToBottom();
                if (LineList.ItemContainerGenerator.ContainerFromItem(row) is ContentPresenter cp &&
                    FindChild<TextBox>(cp) is { } box)
                    box.Focus();
            });
        }

        private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
                if (child is T t) return t;
                if (FindChild<T>(child) is { } found) return found;
            }
            return null;
        }

        private void AddLine_Click(object sender, RoutedEventArgs e) => AddLine(focus: true);

        // 在最後一行的備註按 Enter：加一行並跳到新的一行
        private void LastBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter || sender is not FrameworkElement { DataContext: LineRow row }) return;
            if (_lines.Count > 0 && _lines[^1] == row)
            {
                AddLine(focus: true);
                e.Handled = true;
            }
        }

        private void RemoveLine_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { DataContext: LineRow row }) return;
            _lines.Remove(row);
            if (_lines.Count == 0) _lines.Add(new LineRow());
            MarkDirty();
        }

        // ---------- 儲存 ----------

        private void ShowError(string message, Control? focus = null)
        {
            ErrorText.Text = message;
            ErrorText.Visibility = Visibility.Visible;
            if (focus == null) return;
            focus.Focus();
            if (focus is TextBox t) t.SelectAll();
        }

        private void FocusLine(int index)
        {
            if (index < 0 || index >= _lines.Count) return;
            if (LineList.ItemContainerGenerator.ContainerFromItem(_lines[index]) is ContentPresenter cp)
            {
                cp.BringIntoView();
                if (FindChild<TextBox>(cp) is { } box) box.Focus();
            }
        }

        private void Save_Click(object sender, RoutedEventArgs e) => Save(preview: false);

        private void SavePreview_Click(object sender, RoutedEventArgs e) => Save(preview: true);

        private void Save(bool preview)
        {
            if (DateBox.Date is not { } date)
            {
                ShowError("日期看不懂，請輸入例如 2026/12/18。");
                DateBox.FocusBox();
                return;
            }
            var others = _all.Where(s => s.Id != _editing?.Id);
            if (ManualSlipService.CheckSlipNo(SlipNoBox.Text, others, _editing?.Id) is { } noError)
            {
                ShowError(noError, SlipNoBox);
                return;
            }
            var (lines, error, row) = ManualSlipService.ParseLines(_lines.Select(l => l.ToInput()).ToList());
            if (error != null)
            {
                ShowError(error);
                FocusLine(row);
                return;
            }

            var slip = _editing ?? new ManualSlip();
            slip.SlipNo = SlipNoBox.Text.Trim();
            slip.Date = date;
            slip.Taker = TakerBox.Text.Trim();
            slip.Purpose = PurposeBox.Text.Trim();
            slip.Note = NoteBox.Text.Trim();
            slip.Lines = lines;
            slip.UpdatedAt = DateTime.Now;
            _result = slip;
            _preview = preview;
            _dirty = false;
            DialogResult = true;
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            if (e.Cancel || DialogResult == true || !_dirty) return;
            var answer = MessageBox.Show(this, "這張出貨單還沒儲存，確定要關閉嗎？", "出貨單",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) e.Cancel = true;
        }
    }
}
