using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using materials.Services;

namespace materials.Tests
{
    public sealed class LogoTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "materials-logo-" + Guid.NewGuid().ToString("N"));
        private string Folder => Path.Combine(_dir, "logos");

        public LogoTests() => Directory.CreateDirectory(_dir);
        public void Dispose() => Directory.Delete(_dir, true);

        private string Svg(string name, string body, string attributes = "viewBox=\"0 0 100 50\"")
        {
            var path = Path.Combine(_dir, name);
            File.WriteAllText(path, $"<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" {attributes}>{body}</svg>");
            return path;
        }

        private string Png(string name, int width, int height, Color color)
        {
            var pixels = new byte[width * height * 4];
            for (int i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (color.B, color.G, color.R, color.A);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4)));
            var path = Path.Combine(_dir, name);
            using var stream = File.Create(path);
            encoder.Save(stream);
            return path;
        }

        /// <summary>畫成點陣圖，回傳所有不透明的點。</summary>
        private static List<Color> Render(ImageSource image)
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen()) dc.DrawImage(image, new Rect(0, 0, 100, 50));
            var bmp = new RenderTargetBitmap(100, 50, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(visual);
            var px = new byte[100 * 50 * 4];
            bmp.CopyPixels(px, 400, 0);
            return Enumerable.Range(0, px.Length / 4).Where(i => px[i * 4 + 3] == 255)
                .Select(i => Color.FromRgb(px[i * 4 + 2], px[i * 4 + 1], px[i * 4])).ToList();
        }

        [Fact]
        public void Add_CopiesFileSelectsItAndSurvivesReload()
        {
            var source = Svg("公司.SVG", "<rect width='100' height='50'/>");
            var data = new LogoData();
            var logo = LogoService.Add(Folder, data, source);
            File.Delete(source); // 原檔刪掉也要能用

            var loaded = LogoService.Load(Folder);
            Assert.Equal("公司", Assert.Single(loaded.Logos).Name);
            Assert.Equal(logo.Id, loaded.Selected()!.Id);
            Assert.True(File.Exists(LogoService.PathOf(Folder, loaded.Logos[0])));
        }

        [Fact]
        public void Add_SameFileNameGetsNumbered()
        {
            var source = Svg("logo.svg", "<rect width='1' height='1'/>");
            var data = new LogoData();
            LogoService.Add(Folder, data, source);
            LogoService.Add(Folder, data, source);
            Assert.Equal(["logo", "logo (2)"], data.Logos.Select(l => l.Name));
        }

        [Fact]
        public void Add_MissingSourceLeavesListUntouched()
        {
            var data = new LogoData { SelectedId = "x" };
            Assert.ThrowsAny<IOException>(() => LogoService.Add(Folder, data, Path.Combine(_dir, "none.png")));
            Assert.Empty(data.Logos);
            Assert.Equal("x", data.SelectedId);
        }

        [Fact]
        public void Remove_DeletesCopyAndClearsSelectionOnlyWhenSelected()
        {
            var data = new LogoData();
            var a = LogoService.Add(Folder, data, Svg("a.svg", "<rect width='1' height='1'/>"));
            var b = LogoService.Add(Folder, data, Svg("b.svg", "<rect width='1' height='1'/>"));
            LogoService.Remove(Folder, data, a);
            Assert.False(File.Exists(LogoService.PathOf(Folder, a)));
            Assert.Equal(b.Id, data.SelectedId);
            LogoService.Remove(Folder, data, b);
            var loaded = LogoService.Load(Folder);
            Assert.Empty(loaded.Logos);
            Assert.Null(loaded.SelectedId);
        }

        [Fact]
        public void Load_CorruptFileIsBackedUp()
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(Path.Combine(Folder, LogoService.FileName), "{oops");
            Assert.Empty(LogoService.Load(Folder).Logos);
            Assert.Single(Directory.GetFiles(Folder, "*.corrupt-*"));
        }

        [Fact]
        public void PathOf_NeverLeavesFolder() =>
            Assert.Equal(Path.Combine(Folder, "x.png"), LogoService.PathOf(Folder, new LogoEntry { FileName = @"..\..\x.png" }));

        [Theory]
        [InlineData("a.svg", true)]
        [InlineData("a.PNG", true)]
        [InlineData("a.jpg", false)]
        public void IsSupported_SvgAndPngOnly(string name, bool ok) => Assert.Equal(ok, LogoService.IsSupported(name));

        [Fact]
        public void LoadSvg_StylesAndGradientsBecomeGray()
        {
            var path = Svg("c.svg", """
                <defs><style>.a{fill:#e4002b}</style>
                <linearGradient id="g"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient></defs>
                <rect class="a" width="50" height="50"/><rect x="50" width="50" height="25" fill="url(#g)"/>
                <circle cx="75" cy="38" r="8" fill="none" stroke="green" stroke-width="4"/>
                """);
            var image = Assert.IsType<DrawingImage>(LogoImage.Load(path));
            Assert.Equal(2, image.Width / image.Height, 1);
            var colors = Render(image);
            Assert.True(colors.Count > 3000);
            Assert.All(colors, c => Assert.True(c.R == c.G && c.G == c.B, c.ToString()));
            Assert.Contains(colors, c => Math.Abs(c.R - 73) <= 1); // #e4002b 的亮度
        }

        [Fact]
        public void LoadSvg_EmbeddedPngBecomesGrayAndLinkedFileIsNotRead()
        {
            var png = Png("p.png", 20, 20, Colors.Red);
            var embedded = Svg("e.svg", $"<image width='100' height='50' preserveAspectRatio='none' xlink:href='data:image/png;base64,{Convert.ToBase64String(File.ReadAllBytes(png))}'/>");
            var colors = Render(LogoImage.Load(embedded));
            Assert.NotEmpty(colors);
            Assert.All(colors, c => Assert.True(c.R == c.G && c.G == c.B, c.ToString()));

            var linked = Svg("l.svg", $"<image width='100' height='50' xlink:href='{new Uri(png).AbsoluteUri}'/>");
            Assert.True(LogoImage.TryLoad(linked) is not { } image || Render(image).Count == 0);
        }

        [Fact]
        public void LoadPng_GrayKeepsTransparencyAndShrinksHugeImages()
        {
            var small = Assert.IsAssignableFrom<BitmapSource>(LogoImage.Load(Png("s.png", 4, 2, Color.FromArgb(128, 255, 0, 0))));
            var px = new byte[4 * 2 * 4];
            small.CopyPixels(px, 16, 0);
            Assert.Equal([76, 76, 76, 128], px[..4]);

            var big = Assert.IsAssignableFrom<BitmapSource>(LogoImage.Load(Png("b.png", 3000, 1000, Colors.Blue)));
            Assert.Equal((1200, 400), (big.PixelWidth, big.PixelHeight));
        }

        [Fact]
        public void Load_AllWhiteLogoTurnsBlackButWhiteBackgroundStays()
        {
            // 整個白色（深色背景用的版本）：印在白紙上會看不見，改成黑色
            var white = Render(LogoImage.Load(Svg("w.svg", "<rect width='30' height='50' fill='#FFFFFF'/><rect x='70' width='30' height='50' fill='white'/>")));
            Assert.NotEmpty(white);
            Assert.All(white, c => Assert.Equal(Colors.Black, c));
            // 有白色底、或黑白都有：維持原樣
            Assert.All(Render(LogoImage.Load(Png("plain.png", 40, 20, Colors.White))), c => Assert.Equal(Colors.White, c));
            var mixed = Render(LogoImage.Load(Svg("m.svg", "<rect width='30' height='50' fill='#fff'/><rect x='70' width='30' height='50' fill='#000'/>")));
            Assert.Contains(Colors.White, mixed);
            Assert.Contains(Colors.Black, mixed);
        }

        [Fact]
        public void Load_BrokenFilesThrow()
        {
            var bad = Path.Combine(_dir, "bad.png");
            File.WriteAllText(bad, "not an image");
            Assert.ThrowsAny<Exception>(() => LogoImage.Load(bad));
            Assert.ThrowsAny<Exception>(() => LogoImage.Load(Svg("empty.svg", "")));
            var broken = Path.Combine(_dir, "broken.svg");
            File.WriteAllText(broken, "<svg><rect");
            Assert.ThrowsAny<Exception>(() => LogoImage.Load(broken));
        }
    }
}
