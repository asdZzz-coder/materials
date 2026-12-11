using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using materials.Models;
using materials.Services;

namespace materials
{
    /// <summary>
    /// 出貨單的版面（A4 直式）與列印。預覽和列印用同一個版面產生器，所以看到的就是印出來的。
    /// 紙上一律白底，不跟著程式的深淺色主題；品項表格會撐滿整張紙，空白行留給手寫補充。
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

        private static readonly FontFamily Font = new("Microsoft JhengHei UI, Microsoft JhengHei, Segoe UI");
        private static readonly Brush Ink = Frozen(0x1A, 0x1F, 0x29);
        private static readonly Brush Muted = Frozen(0x5B, 0x64, 0x70);
        private static readonly Brush Accent = Frozen(0x1F, 0x3A, 0x5F);     // 深藍：標題、外框
        private static readonly Brush AccentSoft = Frozen(0xE8, 0xEE, 0xF6); // 淡藍：標籤格、表頭
        private static readonly Brush Zebra = Frozen(0xF6, 0xF8, 0xFB);      // 隔行底色
        private static readonly Brush GridLine = Frozen(0xA9, 0xB4, 0xC2);

        private const double Outer = 1.4; // 外框粗細
        private const double Inner = 0.75; // 內格線粗細

        private static Brush Frozen(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        public static int PageCount(IssueSlip slip) => StockService.SlipPages(slip.Lines.Count, RowsPerPage).Count;

        /// <summary>產生每一頁（每次呼叫都是新的物件，預覽和列印各用一份）。</summary>
        public static List<FrameworkElement> BuildPages(IssueSlip slip, string title, DateTime printedAt)
        {
            var pages = StockService.SlipPages(slip.Lines.Count, RowsPerPage);
            return pages.Select((p, i) => BuildPage(slip, title.Trim(), printedAt, i, pages.Count, p.Start, p.Count)).ToList();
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

        private static Border Box(UIElement child, Thickness? margin = null) => new()
        {
            BorderBrush = Accent, BorderThickness = new Thickness(Outer), Child = child, Margin = margin ?? new Thickness(0),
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
            Cell(text, lastCol, lastRow, AccentSoft, 12.5, FontWeights.SemiBold, Accent, TextAlignment.Center);

        private static FrameworkElement BuildPage(IssueSlip slip, string title, DateTime printedAt, int page, int pages, int start, int count)
        {
            bool last = page == pages - 1;
            var root = new Grid { Width = PageWidth, Height = PageHeight, Background = Brushes.White };
            root.Children.Add(new Border { Height = 8, VerticalAlignment = VerticalAlignment.Top, Background = Accent });

            var body = new Grid { Margin = new Thickness(46, 40, 46, 28) };
            foreach (var h in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
                body.RowDefinitions.Add(new RowDefinition { Height = h });
            root.Children.Add(body);

            Place(body, Header(slip, title), 0, 0);
            Place(body, Info(slip), 1, 0);
            Place(body, ItemTable(slip, start, count, last ? Math.Max(MinRowsOnLastPage, count) : RowsPerPage, last), 2, 0);
            Place(body, last ? Closing(slip) : ContinueNote(), 3, 0);
            Place(body, Footer(printedAt, page, pages), 4, 0);
            return root;
        }

        // 抬頭、大標題，右邊是單號與日期
        private static FrameworkElement Header(IssueSlip slip, string title)
        {
            var panel = new StackPanel();
            var top = Columns(-1, 250);

            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
            if (title.Length > 0)
            {
                var t = Text(title, 17, FontWeights.SemiBold, Accent);
                t.Margin = new Thickness(0, 0, 0, 2);
                left.Children.Add(t);
            }
            left.Children.Add(Text("出　貨　單", 32, FontWeights.Bold));
            Place(top, left, 0, 0);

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
            panel.Children.Add(new Border { Height = 2.5, Background = Accent, Margin = new Thickness(0, 14, 0, 14) });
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
                h.BorderBrush = Accent;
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
                    Place(grid, Cell((start + r + 1).ToString(), false, lastRow, fill, brush: Muted, align: TextAlignment.Center), row, 0);
                    Place(grid, Cell(line.Name, false, lastRow, fill, weight: FontWeights.SemiBold), row, 1);
                    Place(grid, Cell(line.Spec, false, lastRow, fill, brush: Muted), row, 2);
                    Place(grid, Cell(QuantityText.Format(line.Quantity), false, lastRow, fill, 14, FontWeights.SemiBold, align: TextAlignment.Right), row, 3);
                    Place(grid, Cell(line.Unit, false, lastRow, fill, align: TextAlignment.Center), row, 4);
                    Place(grid, Cell("", true, lastRow, fill), row, 5);
                }
                else if (last && r == count && count > 0)
                {
                    // 「以下空白」：合併成一格，避免之後被人在空白行補寫
                    Place(grid, Cell("", false, lastRow, fill), row, 0);
                    Place(grid, Cell("－　以　下　空　白　－", true, lastRow, fill, 11.5, brush: Muted, align: TextAlignment.Center), row, 1, cols - 1);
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

            var total = Text($"合計　共 {slip.Lines.Count} 項", 13.5, FontWeights.SemiBold, Accent);
            total.HorizontalAlignment = HorizontalAlignment.Right;
            total.Margin = new Thickness(0, 8, 4, 0);
            panel.Children.Add(total);

            var note = Columns(84, -1);
            note.RowDefinitions.Add(new RowDefinition { Height = new GridLength(54) });
            Place(note, Label("備　　註", false, true), 0, 0);
            Place(note, Cell("", true, true), 0, 1);
            panel.Children.Add(Box(note, new Thickness(0, 8, 0, 12)));

            var signs = Columns(-1, -1, -1);
            signs.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
            signs.RowDefinitions.Add(new RowDefinition { Height = new GridLength(66) });
            string[] labels = ["發料人", "領料人簽收", "簽收日期"];
            for (int c = 0; c < labels.Length; c++)
            {
                bool lastCol = c == labels.Length - 1;
                Place(signs, Label(labels[c], lastCol, false), 0, c);
                Place(signs, Cell(c == 2 ? "　　　年　　　月　　　日" : "", lastCol, true, brush: Muted, align: TextAlignment.Center), 1, c);
            }
            panel.Children.Add(Box(signs));
            return panel;
        }

        private static FrameworkElement ContinueNote()
        {
            var t = Text("（續下頁）", 12, brush: Muted);
            t.HorizontalAlignment = HorizontalAlignment.Right;
            t.Margin = new Thickness(0, 8, 4, 0);
            return t;
        }

        private static FrameworkElement Footer(DateTime printedAt, int page, int pages)
        {
            var footer = new DockPanel();
            var pageNo = Text($"第 {page + 1} / {pages} 頁", 10, brush: Muted);
            DockPanel.SetDock(pageNo, Dock.Right);
            footer.Children.Add(pageNo);
            footer.Children.Add(Text($"列印時間：{printedAt:yyyy/MM/dd HH:mm}", 10, brush: Muted));
            return new Border
            {
                BorderBrush = GridLine, BorderThickness = new Thickness(0, Inner, 0, 0),
                Margin = new Thickness(0, 14, 0, 0), Padding = new Thickness(0, 6, 0, 0), Child = footer,
            };
        }

        /// <summary>跳出 Windows 列印對話框（可選印表機，或選「Microsoft Print to PDF」存成 PDF），按列印就印。回傳是否有送出列印。</summary>
        public static bool Print(Window owner, IssueSlip slip, string title)
        {
            var dlg = new PrintDialog { UserPageRangeEnabled = false };
            try
            {
                dlg.PrintTicket.PageMediaSize = new PageMediaSize(PageMediaSizeName.ISOA4);
                dlg.PrintTicket.PageOrientation = PageOrientation.Portrait;
            }
            catch (Exception) { /* 有些印表機驅動不接受預設紙張設定，就用印表機自己的預設 */ }
            if (dlg.ShowDialog() != true) return false;

            var doc = new FixedDocument();
            doc.DocumentPaginator.PageSize = new Size(PageWidth, PageHeight);
            foreach (var element in BuildPages(slip, title, DateTime.Now))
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
            dlg.PrintDocument(doc.DocumentPaginator, $"出貨單 {slip.SlipNo}");
            return true;
        }
    }
}
