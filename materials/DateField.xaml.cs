using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using materials.Services;

namespace materials
{
    public partial class DateField : UserControl
    {
        public DateField()
        {
            InitializeComponent();
            SetDate(DateTime.Today);
        }

        /// <summary>輸入框裡的日期；看不懂時為 null。</summary>
        public DateTime? Date => DateText.TryParse(Box.Text, DateTime.Today, out var d) ? d : null;

        /// <summary>日期改變時（打字、按按鈕）。</summary>
        public event Action? DateChanged;

        public void SetDate(DateTime date) => Box.Text = DateText.Format(date);

        /// <summary>清空（選填的日期欄，例如預計歸還日）。</summary>
        public void Clear() => Box.Clear();

        public bool IsEmpty => Box.Text.Trim().Length == 0;

        /// <summary>欄位空白時顯示的灰色提示文字。</summary>
        public string Placeholder
        {
            get => PlaceholderText.Text;
            set { PlaceholderText.Text = value; UpdatePlaceholder(); }
        }

        private void UpdatePlaceholder() =>
            PlaceholderText.Visibility = IsEmpty && PlaceholderText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        public void FocusBox()
        {
            Box.Focus();
            Box.SelectAll();
        }

        private void Shift(int days)
        {
            var d = Date ?? DateTime.Today;
            SetDate(d.AddDays(days));
        }

        private void Prev_Click(object sender, RoutedEventArgs e) => Shift(-1);

        private void Next_Click(object sender, RoutedEventArgs e) => Shift(1);

        private void Today_Click(object sender, RoutedEventArgs e) => SetDate(DateTime.Today);

        private void Box_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (PlaceholderText != null) UpdatePlaceholder();
            DateChanged?.Invoke();
        }

        // 離開欄位時把「1210」「今天」這類寫法整理成完整日期
        private void Box_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (Date is { } d) SetDate(d);
        }
    }
}
