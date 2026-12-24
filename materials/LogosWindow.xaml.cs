using System.IO;
using System.Windows;
using System.Windows.Media;
using materials.Services;
using Microsoft.Win32;

namespace materials
{
    /// <summary>管理出貨單左上角的 LOGO：新增（SVG、PNG）、刪除，每次更動都立刻存檔。</summary>
    public partial class LogosWindow : Window
    {
        private record LogoRow(LogoEntry Logo, ImageSource? Image)
        {
            public string Name => Logo.Name;
            public string Detail => Image == null ? "讀不到圖檔，請刪除後重新新增" : Path.GetExtension(Logo.FileName).TrimStart('.').ToUpperInvariant();
            public override string ToString() => Name;
        }

        private readonly LogoData _data;

        private LogosWindow(LogoData data)
        {
            InitializeComponent();
            _data = data;
            Refresh();
        }

        /// <summary>直接修改 data；新增的 LOGO 會設為選用，刪掉選用中的則改成不印。</summary>
        public static void Open(Window owner, LogoData data) => new LogosWindow(data) { Owner = owner }.ShowDialog();

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            WindowTheme.ApplyTitleBar(this);
        }

        private void Refresh(LogoEntry? select = null)
        {
            var rows = _data.Logos.Select(l => new LogoRow(l, LogoImage.TryLoad(LogoService.PathOf(l)))).ToList();
            LogoList.ItemsSource = rows;
            EmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (rows.FirstOrDefault(r => r.Logo == select) is { } row)
            {
                LogoList.SelectedItem = row;
                LogoList.ScrollIntoView(row);
            }
        }

        private void Add_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "選擇 LOGO 圖檔",
                Filter = "LOGO 圖檔 (*.svg;*.png)|*.svg;*.png",
                Multiselect = true,
            };
            if (dlg.ShowDialog(this) != true) return;

            var problems = new List<string>();
            LogoEntry? added = null;
            foreach (var path in dlg.FileNames)
            {
                try
                {
                    if (LogoService.Validate(path) is { } error)
                    {
                        problems.Add($"{Path.GetFileName(path)}：{error}");
                        continue;
                    }
                    // 先確定真的讀得出來，再加進清單
                    if (LogoImage.TryLoad(path) == null)
                    {
                        problems.Add($"{Path.GetFileName(path)}：讀不出來，檔案可能壞掉了，或不是真的 SVG / PNG 檔。");
                        continue;
                    }
                    added = LogoService.Add(_data, path);
                }
                catch (Exception ex)
                {
                    problems.Add($"{Path.GetFileName(path)}：{ex.Message}");
                }
            }
            Refresh(added);
            if (problems.Count > 0)
                MessageBox.Show(this, "這些檔案沒有加進來：\n\n" + string.Join("\n", problems), "新增 LOGO", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not LogoRow row) return;
            var answer = MessageBox.Show(this, $"確定要刪除 LOGO「{row.Name}」嗎？\n（只刪除程式裡的複本，你原本的圖檔不受影響）", "刪除 LOGO",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return;
            try
            {
                LogoService.Remove(_data, row.Logo);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"刪除失敗：{ex.Message}", "刪除 LOGO", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            Refresh();
        }
    }
}
