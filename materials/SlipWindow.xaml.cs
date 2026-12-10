using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using materials.Models;

namespace materials
{
    public partial class SlipWindow : Window
    {
        private const double PreviewScale = 0.9;

        private readonly IssueSlip _slip;
        private readonly DateTime _openedAt = DateTime.Now;

        private SlipWindow(IssueSlip slip, string title)
        {
            InitializeComponent();
            _slip = slip;
            Title = $"出貨單 {slip.SlipNo}";
            TitleBox.Text = title;
            // 小螢幕（例如筆電）上不要讓視窗超出可用範圍
            Height = Math.Min(Height, SystemParameters.WorkArea.Height - 40);
            RenderPages();
        }

        /// <summary>開啟出貨單預覽；回傳關閉時的抬頭文字（讓主視窗記住）。</summary>
        public static string Open(Window owner, IssueSlip slip, string title)
        {
            var w = new SlipWindow(slip, title) { Owner = owner };
            w.ShowDialog();
            return w.TitleBox.Text.Trim();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            Services.WindowTheme.ApplyTitleBar(this);
        }

        private void RenderPages()
        {
            Pages.Children.Clear();
            foreach (var page in SlipDocument.BuildPages(_slip, TitleBox.Text, _openedAt))
            {
                Pages.Children.Add(new Border
                {
                    Child = page,
                    Margin = new Thickness(0, 0, 0, 20),
                    LayoutTransform = new ScaleTransform(PreviewScale, PreviewScale),
                    Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Direction = 270, Opacity = 0.18 },
                });
            }
        }

        private void TitleBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (IsInitialized) RenderPages();
        }

        private void Print_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (SlipDocument.Print(this, _slip, TitleBox.Text))
                    Title = $"出貨單 {_slip.SlipNo}（已送出列印）";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"列印失敗：{ex.Message}", "列印", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
