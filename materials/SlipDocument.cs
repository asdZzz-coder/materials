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
    /// 紙上一律白底黑字，不跟著程式的深淺色主題。
    /// </summary>
    internal static class SlipDocument
    {
        // A4 = 210 × 297 mm，WPF 單位是 1/96 英寸
        public const double PageWidth = 210 / 25.4 * 96;
        public const double PageHeight = 297 / 25.4 * 96;
        private const double Margin = 56;
        public const int RowsPerPage = 15;

        private static readonly FontFamily Font = new("Microsoft JhengHei UI, Microsoft JhengHei, Segoe UI");
        private static readonly Brush Ink = Brushes.Black;
        private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55));
        private static readonly Brush Line = new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33));
        private static readonly Brush HeaderFill = new SolidColorBrush(Color.FromRgb(0xEE, 0xEE, 0xEE));

        public static int PageCount(IssueSlip slip) => Math.Max(1, (slip.Lines.Count + RowsPerPage - 1) / RowsPerPage);

        /// <summary>產生每一頁（每次呼叫都是新的物件，預覽和列印各用一份）。</summary>
        public static List<FrameworkElement> BuildPages(IssueSlip slip, string title, DateTime printedAt)
        {
            int pages = PageCount(slip);
            return Enumerable.Range(0, pages).Select(p => BuildPage(slip, title, printedAt, p, pages)).ToList();
        }

        private static TextBlock Text(string text, double size, FontWeight? weight = null, Brush? brush = null) => new()
        {
            Text = text, FontSize = size, FontFamily = Font, FontWeight = weight ?? FontWeights.Normal,
            Foreground = brush ?? Ink, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
        };

        private static FrameworkElement BuildPage(IssueSlip slip, string title, DateTime printedAt, int page, int pages)
        {
            var root = new Grid { Width = PageWidth, Height = PageHeight, Background = Brushes.White };
            var body = new DockPanel { Margin = new Thickness(Margin), LastChildFill = true };
            root.Children.Add(body);

            // 頁尾：列印時間、頁碼
            var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            var pageNo = Text($"第 {page + 1} / {pages} 頁", 10, brush: Muted);
            DockPanel.SetDock(pageNo, Dock.Right);
            footer.Children.Add(pageNo);
            footer.Children.Add(Text($"列印時間：{printedAt:yyyy/MM/dd HH:mm}", 10, brush: Muted));
            DockPanel.SetDock(footer, Dock.Bottom);
            body.Children.Add(footer);

            var content = new StackPanel();
            body.Children.Add(content);

            // 抬頭與標題
            if (title.Trim().Length > 0)
            {
                var t = Text(title.Trim(), 15, FontWeights.SemiBold);
                t.HorizontalAlignment = HorizontalAlignment.Center;
                t.TextAlignment = TextAlignment.Center;
                content.Children.Add(t);
            }
            var heading = Text("出　貨　單", 26, FontWeights.Bold);
            heading.HorizontalAlignment = HorizontalAlignment.Center;
            heading.Margin = new Thickness(0, title.Trim().Length > 0 ? 6 : 0, 0, 22);
            content.Children.Add(heading);

            // 單號、日期、領料人、用途
            var info = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            info.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            info.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            info.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            info.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            AddInfo(info, 0, 0, "單　　號", slip.SlipNo);
            AddInfo(info, 0, 2, "出料日期", slip.Date.ToString("yyyy/MM/dd"));
            AddInfo(info, 1, 0, "領 料 人", slip.Taker);
            AddInfo(info, 1, 2, "用　　途", slip.Purpose);
            content.Children.Add(info);

            // 品項表格：每頁固定行數，不足的補空白行，印出來像一張表單
            var table = new Grid();
            double[] widths = [48, 0, 0, 84, 64]; // 0 = 平分剩下的寬度
            foreach (var w in widths)
                table.ColumnDefinitions.Add(new ColumnDefinition { Width = w > 0 ? new GridLength(w) : new GridLength(1, GridUnitType.Star) });
            string[] headers = ["項次", "品　名", "規　格", "數　量", "單位"];
            table.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });
            for (int c = 0; c < headers.Length; c++)
                AddCell(table, 0, c, headers[c], header: true);

            for (int r = 0; r < RowsPerPage; r++)
            {
                int index = page * RowsPerPage + r;
                table.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
                if (index < slip.Lines.Count)
                {
                    var line = slip.Lines[index];
                    AddCell(table, r + 1, 0, (index + 1).ToString(), align: TextAlignment.Center);
                    AddCell(table, r + 1, 1, line.Name);
                    AddCell(table, r + 1, 2, line.Spec);
                    AddCell(table, r + 1, 3, QuantityText.Format(line.Quantity), align: TextAlignment.Right);
                    AddCell(table, r + 1, 4, line.Unit, align: TextAlignment.Center);
                }
                else
                {
                    for (int c = 0; c < headers.Length; c++) AddCell(table, r + 1, c, "");
                }
            }
            content.Children.Add(table);

            // 最後一頁：合計與簽名欄
            if (page == pages - 1)
            {
                var total = Text($"共 {slip.Lines.Count} 項", 12, FontWeights.SemiBold);
                total.HorizontalAlignment = HorizontalAlignment.Right;
                total.Margin = new Thickness(0, 8, 2, 0);
                content.Children.Add(total);

                var signs = new Grid { Margin = new Thickness(0, 44, 0, 0) };
                signs.ColumnDefinitions.Add(new ColumnDefinition());
                signs.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
                signs.ColumnDefinitions.Add(new ColumnDefinition());
                AddSign(signs, 0, "發料人");
                AddSign(signs, 2, "領料人簽收");
                content.Children.Add(signs);
            }
            return root;
        }

        private static void AddInfo(Grid grid, int row, int col, string label, string value)
        {
            while (grid.RowDefinitions.Count <= row) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = Text(label + "：", 12, brush: Muted);
            l.Margin = new Thickness(0, 4, 6, 4);
            Grid.SetRow(l, row);
            Grid.SetColumn(l, col);
            grid.Children.Add(l);
            var v = Text(value, 13, FontWeights.SemiBold);
            v.Margin = new Thickness(0, 4, 16, 4);
            Grid.SetRow(v, row);
            Grid.SetColumn(v, col + 1);
            grid.Children.Add(v);
        }

        private static void AddCell(Grid table, int row, int col, string text, bool header = false, TextAlignment align = TextAlignment.Left)
        {
            var cell = new Border
            {
                BorderBrush = Line,
                // 每格畫右邊與下面的線；第一欄多畫左線、第一列多畫上線，相鄰格線就不會重疊變粗
                BorderThickness = new Thickness(col == 0 ? 1 : 0, row == 0 ? 1 : 0, 1, 1),
                Background = header ? HeaderFill : Brushes.White,
                Padding = new Thickness(8, 0, 8, 0),
            };
            var t = Text(text, header ? 12 : 12.5, header ? FontWeights.SemiBold : FontWeights.Normal);
            t.TextAlignment = header ? TextAlignment.Center : align;
            t.TextWrapping = TextWrapping.NoWrap;
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            cell.Child = t;
            Grid.SetRow(cell, row);
            Grid.SetColumn(cell, col);
            table.Children.Add(cell);
        }

        private static void AddSign(Grid grid, int col, string label)
        {
            var panel = new DockPanel();
            var l = Text(label + "：", 12, brush: Muted);
            l.VerticalAlignment = VerticalAlignment.Bottom;
            panel.Children.Add(l);
            panel.Children.Add(new Border { BorderBrush = Line, BorderThickness = new Thickness(0, 0, 0, 1), Height = 28 });
            Grid.SetColumn(panel, col);
            grid.Children.Add(panel);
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
