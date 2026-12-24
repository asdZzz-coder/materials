using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using materials.Models;
using materials.Services;

namespace materials
{
    public partial class SlipWindow : Window
    {
        private const double PreviewScale = 0.9;

        /// <summary>LOGO 選單的一項；Logo 是 null 表示「不印 LOGO」。</summary>
        private record LogoChoice(LogoEntry? Logo, string Name, ImageSource? Image)
        {
            public override string ToString() => Name;
        }

        private readonly IssueSlip _slip;
        private readonly DateTime _openedAt = DateTime.Now;
        private readonly LogoData _logos;
        private bool _fillingLogos;

        private SlipWindow(IssueSlip slip, string title)
        {
            InitializeComponent();
            _slip = slip;
            Title = $"出貨單 {slip.SlipNo}";
            TitleBox.Text = title;
            _logos = LoadLogos();
            FillLogos();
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
            WindowTheme.ApplyTitleBar(this);
        }

        private static LogoData LoadLogos()
        {
            // LOGO 讀不到不影響開單和列印，當成沒有 LOGO
            try { return LogoService.Load(); }
            catch (Exception) { return new(); }
        }

        private ImageSource? CurrentLogo => (LogoBox.SelectedItem as LogoChoice)?.Image;

        private void FillLogos()
        {
            var choices = new List<LogoChoice> { new(null, "不印 LOGO", null) };
            foreach (var logo in _logos.Logos)
            {
                var image = LogoImage.TryLoad(LogoService.PathOf(logo));
                choices.Add(new(logo, image == null ? logo.Name + "（讀不到圖檔）" : logo.Name, image));
            }
            _fillingLogos = true;
            LogoBox.ItemsSource = choices;
            LogoBox.SelectedItem = choices.FirstOrDefault(c => c.Logo != null && c.Logo.Id == _logos.SelectedId) ?? choices[0];
            _fillingLogos = false;
        }

        private void LogoBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_fillingLogos || LogoBox.SelectedItem is not LogoChoice choice) return;
            RenderPages();
            _logos.SelectedId = choice.Logo?.Id;
            try
            {
                LogoService.Save(_logos);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"沒辦法記住選用的 LOGO（這次列印不受影響）：{ex.Message}", "LOGO", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void ManageLogos_Click(object sender, RoutedEventArgs e)
        {
            LogosWindow.Open(this, _logos);
            FillLogos();
            RenderPages();
        }

        private void RenderPages()
        {
            Pages.Children.Clear();
            foreach (var page in SlipDocument.BuildPages(_slip, TitleBox.Text, CurrentLogo, _openedAt))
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
                if (SlipDocument.Print(this, _slip, TitleBox.Text, CurrentLogo))
                    Title = $"出貨單 {_slip.SlipNo}（已送出列印）";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"列印失敗：{ex.Message}", "列印", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
