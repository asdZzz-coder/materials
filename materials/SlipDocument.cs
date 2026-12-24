using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using materials.Models;
using materials.Services;

namespace materials
{
    /// <summary>
    /// 出貨單的版面（A4 直式）與列印。預覽和列印用同一個版面產生器，所以看到的就是印出來的。
    /// 紙上一律白底，不跟著程式的深淺色主題；品項表格會撐滿整張紙，空白行留給手寫補充。
    /// 每張單都有兩聯（收執聯、廠商聯），除了聯別名稱以外內容完全一樣；左邊有兩個打孔位置。
    /// </summary>
    internal static class SlipDocument
    {
        // A4 = 210 × 297 mm，WPF 單位是 1/96 英寸
        public const double PageWidth = 210 / 25.4 * 96;
        public const double PageHeight = 297 / 25.4 * 96;

        /// <summary>每頁最多幾筆品項：放滿才換頁（最後一頁連簽名欄也放得下）。</summary>
        public const int RowsPerPage = 26;
        /// <summary>最後一頁品項少時，表格至少畫幾行（空白行讓表格撐滿整張紙）。</summary>
        public const int MinRowsOnLastPage = 18;

        /// <summary>每張單要印的各聯，內容都一樣，只有聯別名稱不同。</summary>
        public static readonly IReadOnlyList<string> Copies = ["收執聯", "廠商聯"];

        // 左邊的打孔位置：兩孔中心相距 8 公分、上下置中；孔徑 6 mm、孔中心離紙邊 12 mm 是一般雙孔打孔機的規格
        private const double Mm = 96 / 25.4;
        private const double HoleSpacing = 80 * Mm;
        private const double HoleFromEdge = 12 * Mm;
        private const double HoleSize = 6 * Mm;
        // 左邊界要比孔的右緣（15 mm）寬，打孔才不會打到表格
        private static readonly Thickness BodyMargin = new(19 * Mm, 40, 10 * Mm, 28);

        // 左上角 LOGO 最大約 4 × 1.9 公分：高度跟右邊的單號框一樣，寬度留得下大標題和聯別
        private const double LogoMaxWidth = 150;
        private const double LogoMaxHeight = 71;

        private static readonly FontFamily Font = new("Microsoft JhengHei UI, Microsoft JhengHei, Segoe UI");
        // 一律黑白：字全部黑色，底色只用淺灰，印在黑白印表機上也清楚
        private static readonly Brush Ink = Brushes.Black;                    // 文字、外框、粗線
        private static readonly Brush LabelFill = Frozen(0xE6, 0xE6, 0xE6);   // 淺灰：標籤格、表頭
        private static readonly Brush Zebra = Frozen(0xF5, 0xF5, 0xF5);       // 隔行底色
        private static readonly Brush Band = Frozen(0xD9, 0xD9, 0xD9);        // 頁面最上方的細帶
        private static readonly Brush GridLine = Frozen(0x8C, 0x8C, 0x8C);    // 內格線

        private const double Outer = 1.4; // 外框粗細
        private const double Inner = 0.75; // 內格線粗細

        private static Brush Frozen(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        /// <summary>產生每一聯的每一頁：先整份收執聯、再整份廠商聯，頁碼各聯分開算（每次呼叫都是新的物件，預覽和列印各用一份）。</summary>
        public static List<FrameworkElement> BuildPages(IssueSlip slip, string title, ImageSource? logo, DateTime printedAt)
        {
            var pages = StockService.SlipPages(slip.Lines.Count, RowsPerPage);
            return Copies.SelectMany(copy => pages.Select((p, i) =>
                BuildPage(slip, title.Trim(), logo, copy, printedAt, i, pages.Count, p.Start, p.Count))).ToList();
        }

        private static TextBlock Text(string text, double size, FontWeight? weight = null, Brush? brush = null) => new()
        {
            Text = text, FontSize = size, FontFamily = Font, FontWeight = weight ?? FontWeights.Normal,
            Foreground = brush ?? Ink, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
        };

        private static void Place(Grid grid, UIElement element, int row, int col, int colSpan = 1)
        {
            Grid.SetRow(element, row);
            Grid.SetColumn(element, col);
            if (colSpan > 1) Grid.SetColumnSpan(element, colSpan);
            grid.Children.Add(element);
        }

        private static Grid Columns(params double[] widths)
        {
            // 正數 = 固定寬度；負數 = 依比例分剩下的寬度
            var grid = new Grid();
            foreach (var w in widths)
                grid.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = w > 0 ? new GridLength(w) : new GridLength(-w, GridUnitType.Star),
                });
            return grid;
        }

        /// <summary>
        /// 畫 LOGO。SVG 直接畫出向量圖形，不用 Image：Image 印出去會變成 VisualBrush，有些印表機驅動處理不好。
        /// </summary>
        private sealed class LogoElement : FrameworkElement
        {
            private readonly ImageSource _logo;

            public LogoElement(ImageSource logo)
            {
                _logo = logo;
                RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            }

            protected override void OnRender(DrawingContext dc)
            {
                if (_logo is not DrawingImage { Drawing: { } drawing })
                {
                    dc.DrawImage(_logo, new Rect(0, 0, ActualWidth, ActualHeight));
                    return;
                }
                var bounds = drawing.Bounds;
                dc.PushTransform(new ScaleTransform(ActualWidth / bounds.Width, ActualHeight / bounds.Height));
                dc.PushTransform(new TranslateTransform(-bounds.X, -bounds.Y));
                dc.DrawDrawing(drawing);
                dc.Pop();
                dc.Pop();
            }
        }

        private static Border Box(UIElement child, Thickness? margin = null) => new()
        {
            BorderBrush = Ink, BorderThickness = new Thickness(Outer), Child = child, Margin = margin ?? new Thickness(0),
        };

        /// <summary>表格的一格：只畫右線和下線（最右欄、最下列不畫，交給外框），相鄰格線就不會重疊變粗。</summary>
        private static Border Cell(string text, bool lastCol, bool lastRow, Brush? fill = null, double size = 13,
            FontWeight? weight = null, Brush? brush = null, TextAlignment align = TextAlignment.Left, bool wrap = false)
        {
            var t = Text(text, size, weight, brush);
            t.TextAlignment = align;
            if (!wrap)
            {
                t.TextWrapping = TextWrapping.NoWrap;
                t.TextTrimming = TextTrimming.CharacterEllipsis;
            }
            return new Border
            {
                BorderBrush = GridLine,
                BorderThickness = new Thickness(0, 0, lastCol ? 0 : Inner, lastRow ? 0 : Inner),
                Background = fill ?? Brushes.Transparent,
                Padding = new Thickness(10, 1, 10, 1),
                Child = t,
            };
        }

        private static Border Label(string text, bool lastCol, bool lastRow) =>
            Cell(text, lastCol, lastRow, LabelFill, 12.5, FontWeights.SemiBold, Ink, TextAlignment.Center);

        private static FrameworkElement BuildPage(IssueSlip slip, string title, ImageSource? logo, string copy, DateTime printedAt,
            int page, int pages, int start, int count)
        {
            bool last = page == pages - 1;
            var root = new Grid { Width = PageWidth, Height = PageHeight, Background = Brushes.White };
            root.Children.Add(new Border { Height = 8, VerticalAlignment = VerticalAlignment.Top, Background = Band });

            var body = new Grid { Margin = BodyMargin };
            foreach (var h in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
                body.RowDefinitions.Add(new RowDefinition { Height = h });
            root.Children.Add(body);
            root.Children.Add(PunchMark(-HoleSpacing / 2));
            root.Children.Add(PunchMark(HoleSpacing / 2));

            Place(body, Header(slip, title, logo, copy), 0, 0);
            Place(body, Info(slip), 1, 0);
            Place(body, ItemTable(slip, start, count, last ? Math.Max(MinRowsOnLastPage, count) : RowsPerPage, last), 2, 0);
            Place(body, last ? Closing(slip) : ContinueNote(), 3, 0);
            Place(body, Footer(copy, printedAt, page, pages), 4, 0);
            return root;
        }

        /// <summary>打孔位置：跟孔一樣大的圓圈，中間十字是孔中心。offset 是孔中心離紙張上下正中間的距離。</summary>
        private static FrameworkElement PunchMark(double offset)
        {
            const double c = HoleSize / 2, arm = 1.2 * Mm;
            var mark = new Grid
            {
                Width = HoleSize, Height = HoleSize,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(HoleFromEdge - c, PageHeight / 2 + offset - c, 0, 0),
            };
            mark.Children.Add(new Ellipse { Stroke = GridLine, StrokeThickness = Inner });
            mark.Children.Add(new Line { X1 = c - arm, X2 = c + arm, Y1 = c, Y2 = c, Stroke = GridLine, StrokeThickness = Inner });
            mark.Children.Add(new Line { X1 = c, X2 = c, Y1 = c - arm, Y2 = c + arm, Stroke = GridLine, StrokeThickness = Inner });
            return mark;
        }

        // 左上角 LOGO，接著抬頭、大標題和聯別，右邊是單號與日期
        private static FrameworkElement Header(IssueSlip slip, string title, ImageSource? logo, string copy)
        {
            var panel = new StackPanel();
            var top = Columns(-1, 250);

            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 8, 0) };
            if (title.Length > 0)
            {
                var t = Text(title, 17, FontWeights.SemiBold, Ink);
                t.Margin = new Thickness(0, 0, 0, 2);
                left.Children.Add(t);
            }
            var heading = new StackPanel { Orientation = Orientation.Horizontal };
            heading.Children.Add(Text("出　貨　單", 32, FontWeights.Bold));
            var copyName = Text(copy, 16, FontWeights.SemiBold);
            copyName.Margin = new Thickness(12, 3, 12, 4);
            var copyBox = Box(copyName, new Thickness(18, 0, 0, 0));
            copyBox.VerticalAlignment = VerticalAlignment.Center;
            heading.Children.Add(copyBox);
            left.Children.Add(heading);
            if (logo == null)
            {
                Place(top, left, 0, 0);
            }
            else
            {
                // LOGO 依比例縮放到放得下的最大尺寸，右邊接抬頭和大標題
                double scale = Math.Min(LogoMaxWidth / logo.Width, LogoMaxHeight / logo.Height);
                var image = new LogoElement(logo)
                {
                    Width = logo.Width * scale, Height = logo.Height * scale,
                    Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center,
                };
                var withLogo = new DockPanel();
                DockPanel.SetDock(image, Dock.Left);
                withLogo.Children.Add(image);
                withLogo.Children.Add(left);
                Place(top, withLogo, 0, 0);
            }

            var ids = Columns(84, -1);
            ids.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34) });
            ids.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34) });
            Place(ids, Label("單　　號", false, false), 0, 0);
            Place(ids, Cell(slip.SlipNo, true, false, size: 15, weight: FontWeights.SemiBold), 0, 1);
            Place(ids, Label("出料日期", false, true), 1, 0);
            Place(ids, Cell(slip.Date.ToString("yyyy / MM / dd"), true, true, size: 15, weight: FontWeights.SemiBold), 1, 1);
            var idBox = Box(ids);
            idBox.VerticalAlignment = VerticalAlignment.Bottom;
            Place(top, idBox, 0, 1);

            panel.Children.Add(top);
            panel.Children.Add(new Border { Height = 2.5, Background = Ink, Margin = new Thickness(0, 14, 0, 14) });
            return panel;
        }

        // 領料人、用途
        private static FrameworkElement Info(IssueSlip slip)
        {
            var grid = Columns(84, -1, 84, -2);
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = 40 });
            Place(grid, Label("領 料 人", false, true), 0, 0);
            Place(grid, Cell(slip.Taker, false, true, size: 14, weight: FontWeights.SemiBold, wrap: true), 0, 1);
            Place(grid, Label("用　　途", false, true), 0, 2);
            Place(grid, Cell(slip.Purpose, true, true, size: 14, wrap: true), 0, 3);
            return Box(grid, new Thickness(0, 0, 0, 14));
        }

        // 品項表格：每頁固定行數、平分剩下的高度，所以會撐滿整張紙；最後一頁在品項後面標「以下空白」
        private static FrameworkElement ItemTable(IssueSlip slip, int start, int count, int rows, bool last)
        {
            var grid = Columns(50, -2, -1.4, 82, 60, -1.2);
            string[] headers = ["項次", "品　　名", "規　　格", "數　量", "單位", "備　　註"];
            int cols = headers.Length;
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
            for (int r = 0; r < rows; r++) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            for (int c = 0; c < cols; c++)
            {
                var h = Label(headers[c], c == cols - 1, false);
                h.BorderBrush = Ink;
                h.BorderThickness = new Thickness(0, 0, c == cols - 1 ? 0 : Inner, Outer);
                Place(grid, h, 0, c);
            }

            for (int r = 0; r < rows; r++)
            {
                int row = r + 1;
                bool lastRow = r == rows - 1;
                var fill = r % 2 == 1 ? Zebra : null;
                if (r < count)
                {
                    var line = slip.Lines[start + r];
                    Place(grid, Cell((start + r + 1).ToString(), false, lastRow, fill, align: TextAlignment.Center), row, 0);
                    Place(grid, Cell(line.Name, false, lastRow, fill, weight: FontWeights.SemiBold), row, 1);
                    Place(grid, Cell(line.Spec, false, lastRow, fill), row, 2);
                    Place(grid, Cell(QuantityText.Format(line.Quantity), false, lastRow, fill, 14, FontWeights.SemiBold, align: TextAlignment.Right), row, 3);
                    Place(grid, Cell(line.Unit, false, lastRow, fill, align: TextAlignment.Center), row, 4);
                    Place(grid, Cell(line.Note, true, lastRow, fill, 12), row, 5);
                }
                else if (last && r == count && count > 0)
                {
                    // 「以下空白」：合併成一格，避免之後被人在空白行補寫
                    Place(grid, Cell("", false, lastRow, fill), row, 0);
                    Place(grid, Cell("－　以　下　空　白　－", true, lastRow, fill, 11.5, align: TextAlignment.Center), row, 1, cols - 1);
                }
                else
                {
                    for (int c = 0; c < cols; c++) Place(grid, Cell("", c == cols - 1, lastRow, fill), row, c);
                }
            }
            return Box(grid);
        }

        // 最後一頁：合計、備註、簽名欄
        private static FrameworkElement Closing(IssueSlip slip)
        {
            var panel = new StackPanel();

            var total = Text($"合計　共 {slip.Lines.Count} 項", 13.5, FontWeights.SemiBold, Ink);
            total.HorizontalAlignment = HorizontalAlignment.Right;
            total.Margin = new Thickness(0, 8, 4, 0);
            panel.Children.Add(total);

            var note = Columns(84, -1);
            note.RowDefinitions.Add(new RowDefinition { Height = new GridLength(54) });
            Place(note, Label("備　　註", false, true), 0, 0);
            Place(note, Cell(slip.Note, true, true, size: 13, wrap: true), 0, 1);
            panel.Children.Add(Box(note, new Thickness(0, 8, 0, 12)));

            var signs = Columns(-1, -1, -1);
            signs.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
            signs.RowDefinitions.Add(new RowDefinition { Height = new GridLength(66) });
            string[] labels = ["發料人", "領料人簽收", "簽收日期"];
            for (int c = 0; c < labels.Length; c++)
            {
                bool lastCol = c == labels.Length - 1;
                Place(signs, Label(labels[c], lastCol, false), 0, c);
                Place(signs, Cell(c == 2 ? "　　　年　　　月　　　日" : "", lastCol, true, align: TextAlignment.Center), 1, c);
            }
            panel.Children.Add(Box(signs));
            return panel;
        }

        private static FrameworkElement ContinueNote()
        {
            var t = Text("（續下頁）", 12);
            t.HorizontalAlignment = HorizontalAlignment.Right;
            t.Margin = new Thickness(0, 8, 4, 0);
            return t;
        }

        private static FrameworkElement Footer(string copy, DateTime printedAt, int page, int pages)
        {
            var footer = new DockPanel();
            var pageNo = Text($"{copy}　第 {page + 1} / {pages} 頁", 10);
            DockPanel.SetDock(pageNo, Dock.Right);
            footer.Children.Add(pageNo);
            footer.Children.Add(Text($"列印時間：{printedAt:yyyy/MM/dd HH:mm}", 10));
            return new Border
            {
                BorderBrush = GridLine, BorderThickness = new Thickness(0, Inner, 0, 0),
                Margin = new Thickness(0, 14, 0, 0), Padding = new Thickness(0, 6, 0, 0), Child = footer,
            };
        }

        /// <summary>跳出 Windows 列印對話框（可選印表機，或選「Microsoft Print to PDF」存成 PDF），按列印就印。回傳是否有送出列印。</summary>
        public static bool Print(Window owner, IssueSlip slip, string title, ImageSource? logo)
        {
            var dlg = new PrintDialog { UserPageRangeEnabled = false };
            try
            {
                dlg.PrintTicket.PageMediaSize = new PageMediaSize(PageMediaSizeName.ISOA4);
                dlg.PrintTicket.PageOrientation = PageOrientation.Portrait;
            }
            catch (Exception) { /* 有些印表機驅動不接受預設紙張設定，就用印表機自己的預設 */ }
            // 印表機預設雙面時，兩聯會印在同一張紙的正反面，所以預設單面（對話框裡仍可改）
            try { dlg.PrintTicket.Duplexing = Duplexing.OneSided; }
            catch (Exception) { }
            if (dlg.ShowDialog() != true) return false;
            dlg.PrintDocument(BuildDocument(slip, title, logo).DocumentPaginator, $"出貨單 {slip.SlipNo}");
            return true;
        }

        /// <summary>送去印表機的整份文件。</summary>
        public static FixedDocument BuildDocument(IssueSlip slip, string title, ImageSource? logo)
        {
            var doc = new FixedDocument();
            doc.DocumentPaginator.PageSize = new Size(PageWidth, PageHeight);
            foreach (var element in BuildPages(slip, title, logo, DateTime.Now))
            {
                var page = new FixedPage { Width = PageWidth, Height = PageHeight, Background = Brushes.White };
                page.Children.Add(element);
                page.Measure(new Size(PageWidth, PageHeight));
                page.Arrange(new Rect(0, 0, PageWidth, PageHeight));
                page.UpdateLayout();
                var content = new PageContent();
                ((IAddChild)content).AddChild(page);
                doc.Pages.Add(content);
            }
            return doc;
        }
    }
}
