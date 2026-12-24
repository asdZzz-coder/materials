using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SharpVectors.Converters;
using SharpVectors.Dom;
using SharpVectors.Renderers.Wpf;

namespace materials
{
    /// <summary>
    /// 讀取 LOGO 圖檔（SVG、PNG）並轉成灰階：出貨單一律不印彩色。
    /// SVG 保持向量，列印時不會有鋸齒；透明的地方維持透明。
    /// 整個都是白色的 LOGO（給深色背景用的版本）印在白紙上會看不見，自動改印成黑色。
    /// </summary>
    internal static class LogoImage
    {
        // 印在紙上最寬約 4 公分，1200 點已超過 600 dpi；更大的圖先縮小，免得拖慢預覽和列印
        private const int MaxPixels = 1200;

        /// <summary>讀不到或不是圖檔時丟出例外。</summary>
        public static ImageSource Load(string path)
        {
            bool svg = Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase);
            var source = svg ? LoadSvg(path) : LoadBitmap(path);
            if (!(source.Width > 0 && source.Height > 0)) throw new InvalidDataException("圖檔裡沒有內容。");
            var image = Recolor(source, Luma)!;
            if (IsInvisibleOnPaper(image)) image = Recolor(source, (r, g, b) => (byte)(255 - Luma(r, g, b)))!;
            image.Freeze();
            return image;
        }

        /// <summary>同 Load，讀不到時回傳 null。</summary>
        public static ImageSource? TryLoad(string path)
        {
            try { return Load(path); }
            catch (Exception) { return null; }
        }

        private static ImageSource LoadBitmap(string path)
        {
            // 先只讀尺寸，再決定解碼大小；OnLoad 會立刻讀完，不會一直占用檔案
            int width, height;
            using (var stream = File.OpenRead(path))
            {
                var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                (width, height) = (frame.PixelWidth, frame.PixelHeight);
            }
            var bitmap = new BitmapImage();
            using (var stream = File.OpenRead(path))
            {
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                if (Math.Max(width, height) > MaxPixels)
                {
                    if (width >= height) bitmap.DecodePixelWidth = MaxPixels;
                    else bitmap.DecodePixelHeight = MaxPixels;
                }
                bitmap.StreamSource = stream;
                bitmap.EndInit();
            }
            return bitmap;
        }

        // 獨立成一個方法：萬一 SVG 套件載入失敗，只影響 SVG，PNG 照常可用
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ImageSource LoadSvg(string path)
        {
            var settings = new WpfDrawingSettings
            {
                IncludeRuntime = false,
                TextAsGeometry = true,
                // 只畫檔案本身的內容，不去讀 SVG 裡連到網路或其他檔案的圖
                ExternalResourcesAccessMode = ExternalResourcesAccessModes.Ignore,
            };
            using var reader = new FileSvgReader(settings);
            using var stream = File.OpenRead(path);
            var drawing = reader.Read(stream);
            if (drawing == null || drawing.Bounds.IsEmpty) throw new InvalidDataException("SVG 裡沒有可以顯示的圖形。");
            return new DrawingImage(drawing);
        }

        private static byte Luma(byte r, byte g, byte b) => (byte)Math.Round(0.299 * r + 0.587 * g + 0.114 * b);

        /// <summary>背景透明，而且看得到的部分全都接近白色：印在白紙上等於沒印。（有白色底的圖不算，反轉會變成一塊黑。）</summary>
        private static bool IsInvisibleOnPaper(ImageSource image)
        {
            const int size = 200;
            double scale = size / Math.Max(image.Width, image.Height);
            int width = Math.Max(1, (int)(image.Width * scale)), height = Math.Max(1, (int)(image.Height * scale));
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen()) dc.DrawImage(image, new Rect(0, 0, width, height));
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var pixels = new byte[width * height * 4];
            bitmap.CopyPixels(pixels, width * 4, 0);

            int clear = 0;
            for (int i = 0; i < pixels.Length; i += 4)
            {
                int alpha = pixels[i + 3];
                if (alpha < 16) clear++;
                // 顏色已乘上透明度，alpha - 亮度就是疊在白紙上比白色暗多少
                if (alpha - pixels[i] > 40) return false;
            }
            return clear > width * height / 100;
        }

        // 以下把整張圖的顏色逐一換成灰階；tone 決定每個顏色換成多深的灰
        private delegate byte Tone(byte r, byte g, byte b);

        private static Color Recolor(Color c, Tone tone)
        {
            var v = tone(c.R, c.G, c.B);
            return Color.FromArgb(c.A, v, v, v);
        }

        private static BitmapSource Recolor(BitmapSource source, Tone tone)
        {
            var bgra = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int stride = bgra.PixelWidth * 4;
            var pixels = new byte[stride * bgra.PixelHeight];
            bgra.CopyPixels(pixels, stride, 0);
            for (int i = 0; i < pixels.Length; i += 4)
                pixels[i] = pixels[i + 1] = pixels[i + 2] = tone(pixels[i + 2], pixels[i + 1], pixels[i]);
            var result = BitmapSource.Create(bgra.PixelWidth, bgra.PixelHeight, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
            result.Freeze();
            return result;
        }

        private static void Recolor(Drawing drawing, Tone tone)
        {
            switch (drawing)
            {
                case DrawingGroup group:
                    foreach (var child in group.Children) Recolor(child, tone);
                    break;
                case GeometryDrawing shape:
                    shape.Brush = Recolor(shape.Brush, tone);
                    if (shape.Pen is { } pen) pen.Brush = Recolor(pen.Brush, tone);
                    break;
                case GlyphRunDrawing glyphs:
                    glyphs.ForegroundBrush = Recolor(glyphs.ForegroundBrush, tone);
                    break;
                case ImageDrawing picture:
                    picture.ImageSource = Recolor(picture.ImageSource, tone);
                    break;
            }
        }

        private static ImageSource? Recolor(ImageSource? source, Tone tone)
        {
            switch (source)
            {
                case BitmapSource bitmap:
                    return Recolor(bitmap, tone);
                case DrawingImage { Drawing: { } inner }:
                    var copy = inner.Clone();
                    Recolor(copy, tone);
                    return new DrawingImage(copy);
                default:
                    return source;
            }
        }

        private static Brush? Recolor(Brush? brush, Tone tone)
        {
            var copy = brush?.Clone();
            switch (copy)
            {
                case SolidColorBrush solid:
                    solid.Color = Recolor(solid.Color, tone);
                    break;
                case GradientBrush gradient:
                    foreach (var stop in gradient.GradientStops) stop.Color = Recolor(stop.Color, tone);
                    break;
                case ImageBrush image:
                    image.ImageSource = Recolor(image.ImageSource, tone);
                    break;
                case DrawingBrush { Drawing: { } inner }:
                    Recolor(inner, tone);
                    break;
            }
            return copy;
        }
    }
}
