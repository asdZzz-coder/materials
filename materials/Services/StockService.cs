using materials.Models;

namespace materials.Services
{
    public enum StockError
    {
        None, QuantityNotPositive, NotEnoughStock, TooMuchStock, PurposeRequired, BorrowerRequired, TakerRequired,
        NoLines, MoreThanOutstanding, TextTooLong, DueBeforeLend,
    }

    /// <summary>出料單的一行：哪項物料、拿走多少。</summary>
    public record IssueLine(MaterialItem Item, decimal Quantity);

    /// <summary>
    /// 出入庫：入庫、出料、借出、歸還。每個動作都會改物料的數量並留下一筆紀錄；
    /// 出料一次可以拿好幾項，同一次的紀錄共用一個出貨單號，可以印成出貨單；
    /// 借出另外建立借出單，歸還時從借出單扣（可以分次還）。
    /// 這裡只放不碰畫面與檔案的邏輯，方便單元測試。
    /// </summary>
    public static class StockService
    {
        public const int MaxTextLength = 100;

        public static string KindName(RecordKind kind) => kind switch
        {
            RecordKind.In => "入庫",
            RecordKind.Out => "出料",
            RecordKind.Lend => "借出",
            _ => "歸還",
        };

        /// <summary>入庫、歸還會增加庫存；出料、借出會減少。</summary>
        public static bool Adds(RecordKind kind) => kind is RecordKind.In or RecordKind.Return;

        public static string ItemDisplay(string name, string spec) =>
            spec.Trim().Length > 0 ? $"{name.Trim()}（{spec.Trim()}）" : name.Trim();

        public static string DaysAgo(DateTime then, DateTime now) => (now.Date - then.Date).Days switch
        {
            <= 0 => "今天",
            1 => "昨天",
            var d => $"{d} 天前",
        };

        /// <summary>預計歸還的說明：沒填為空字串；過期顯示逾期幾天。</summary>
        public static string DueText(DateTime? due, DateTime today)
        {
            if (due is not { } d) return "";
            int days = (d.Date - today.Date).Days;
            return days switch
            {
                < 0 => $"已逾期 {-days} 天（預計 {d:yyyy/MM/dd} 歸還）",
                0 => "今天要還",
                1 => "明天要還",
                _ => $"預計 {d:yyyy/MM/dd} 歸還（還有 {days} 天）",
            };
        }

        /// <summary>
        /// 檢查一個動作能不能做。onHand 是目前庫存；歸還時 outstanding 是借出單還沒還的數量。
        /// 出料一定要寫用在哪裡，借出一定要寫借給誰（出料的領料人在 CheckIssue 檢查）。
        /// </summary>
        public static StockError Check(RecordKind kind, decimal onHand, decimal quantity,
            string? purpose = null, string? borrower = null, decimal outstanding = 0)
        {
            purpose = CategoryService.Normalize(purpose);
            borrower = CategoryService.Normalize(borrower);
            if (quantity <= 0) return StockError.QuantityNotPositive;
            if (purpose.Length > MaxTextLength || borrower.Length > MaxTextLength) return StockError.TextTooLong;
            switch (kind)
            {
                case RecordKind.In:
                    if (onHand + quantity > QuantityText.Max) return StockError.TooMuchStock;
                    break;
                case RecordKind.Out:
                    if (quantity > onHand) return StockError.NotEnoughStock;
                    if (purpose.Length == 0) return StockError.PurposeRequired;
                    break;
                case RecordKind.Lend:
                    if (quantity > onHand) return StockError.NotEnoughStock;
                    if (borrower.Length == 0) return StockError.BorrowerRequired;
                    break;
                case RecordKind.Return:
                    if (quantity > outstanding) return StockError.MoreThanOutstanding;
                    if (onHand + quantity > QuantityText.Max) return StockError.TooMuchStock;
                    break;
            }
            return StockError.None;
        }

        private static void Ensure(StockError error)
        {
            if (error != StockError.None) throw new InvalidOperationException(error.ToString());
        }

        private static T Ref<T>(T target, MaterialItem item) where T : IItemRef
        {
            target.ItemId = item.Id;
            target.ItemName = item.Name;
            target.ItemSpec = item.Spec;
            target.Unit = item.Unit;
            return target;
        }

        private static void Touch(MaterialItem item, decimal delta, DateTime now)
        {
            item.Quantity = QuantityText.Adjust(item.Quantity, delta);
            item.UpdatedAt = now;
        }

        /// <param name="date">入庫日期（只取日期，時刻用 now 的）；null 表示今天。</param>
        public static StockRecord StockIn(MaterialItem item, decimal quantity, string? note, DateTime now, DateTime? date = null)
        {
            Ensure(Check(RecordKind.In, item.Quantity, quantity, note));
            Touch(item, quantity, now);
            return Ref(new StockRecord
            {
                Kind = RecordKind.In, Quantity = quantity, Purpose = CategoryService.Normalize(note),
                Time = DateText.AtNow(date ?? now, now), Balance = item.Quantity,
            }, item);
        }

        /// <summary>
        /// 檢查出料單：至少一項、要寫領料人與用途、每項數量大於 0 且不超過庫存
        /// （同一項物料出現兩次時合計檢查）。回傳第一個問題與第幾行（-1 表示不是某一行的問題）。
        /// </summary>
        /// <param name="extra">修改出貨單時，每項物料除了目前庫存還可以用多少（這張單原本拿走的數量）。</param>
        public static (StockError Error, int Line) CheckIssue(IReadOnlyList<IssueLine> lines, string? taker, string? purpose,
            Func<MaterialItem, decimal>? extra = null)
        {
            taker = CategoryService.Normalize(taker);
            purpose = CategoryService.Normalize(purpose);
            if (lines.Count == 0) return (StockError.NoLines, -1);
            if (taker.Length == 0) return (StockError.TakerRequired, -1);
            if (purpose.Length == 0) return (StockError.PurposeRequired, -1);
            if (taker.Length > MaxTextLength || purpose.Length > MaxTextLength) return (StockError.TextTooLong, -1);
            var used = new Dictionary<MaterialItem, decimal>(ReferenceEqualityComparer.Instance);
            for (int i = 0; i < lines.Count; i++)
            {
                var (item, qty) = lines[i];
                if (qty <= 0) return (StockError.QuantityNotPositive, i);
                used[item] = used.GetValueOrDefault(item) + qty;
                if (used[item] > item.Quantity + (extra?.Invoke(item) ?? 0)) return (StockError.NotEnoughStock, i);
            }
            return (StockError.None, -1);
        }

        /// <summary>
        /// 出料：一次拿走好幾項，每項記一筆紀錄，共用同一個出貨單號。
        /// date 是出料日期（只取日期，時刻用 now 的，同一天的紀錄仍照先後排）。
        /// </summary>
        public static List<StockRecord> Issue(IReadOnlyList<IssueLine> lines, string taker, string purpose,
            DateTime date, DateTime now, string slipNo)
        {
            Ensure(CheckIssue(lines, taker, purpose).Error);
            var time = DateText.AtNow(date, now);
            var records = new List<StockRecord>();
            foreach (var (item, qty) in lines)
            {
                Touch(item, -qty, now);
                records.Add(Ref(new StockRecord
                {
                    Kind = RecordKind.Out, Quantity = qty, Borrower = CategoryService.Normalize(taker),
                    Purpose = CategoryService.Normalize(purpose), SlipNo = slipNo, Time = time, Balance = item.Quantity,
                }, item));
            }
            return records;
        }

        /// <summary>
        /// 選料視窗列出的物料：只列有庫存的，符合分類篩選，
        /// 關鍵字比對名稱、規格、單位、分類、備註（不分大小寫），依名稱排序。
        /// </summary>
        public static List<MaterialItem> Pickable(IEnumerable<MaterialItem> items, CategoryFilter category, string? keyword)
        {
            var k = (keyword ?? "").Trim();
            return items.Where(i => i.Quantity > 0 && category.Matches(i) &&
                                    (k.Length == 0 ||
                                     i.Name.Contains(k, StringComparison.OrdinalIgnoreCase) ||
                                     i.Spec.Contains(k, StringComparison.OrdinalIgnoreCase) ||
                                     i.Unit.Contains(k, StringComparison.OrdinalIgnoreCase) ||
                                     i.Category.Contains(k, StringComparison.OrdinalIgnoreCase) ||
                                     i.Note.Contains(k, StringComparison.OrdinalIgnoreCase)))
                        .OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
                        .ToList();
        }

        /// <summary>下一個出貨單號：出料日期 + 當天流水號，例如 20261210-001。</summary>
        public static string NextSlipNo(IEnumerable<StockRecord> records, DateTime date)
        {
            var prefix = date.ToString("yyyyMMdd") + "-";
            int last = records.Where(r => r.SlipNo.StartsWith(prefix, StringComparison.Ordinal))
                              .Select(r => int.TryParse(r.SlipNo[prefix.Length..], out var n) ? n : 0)
                              .DefaultIfEmpty(0).Max();
            return prefix + (last + 1).ToString("000");
        }

        /// <summary>從紀錄把一張出貨單組回來（重印用）；找不到這個單號時回傳 null。</summary>
        public static IssueSlip? Slip(IEnumerable<StockRecord> records, string slipNo)
        {
            var rows = records.Where(r => r.Kind == RecordKind.Out && r.SlipNo == slipNo).ToList();
            if (rows.Count == 0) return null;
            var first = rows[0];
            return new IssueSlip(slipNo, first.Time, first.Borrower, first.Purpose,
                rows.Select(r => new SlipLine(r.ItemName, r.ItemSpec, r.Quantity, r.Unit)).ToList());
        }

        // ---------- 修改 / 刪除出貨單 ----------

        private static List<StockRecord> SlipRecords(IEnumerable<StockRecord> records, string slipNo) =>
            slipNo.Length == 0 ? [] : records.Where(r => r.Kind == RecordKind.Out && r.SlipNo == slipNo).ToList();

        /// <summary>
        /// 出貨單目前的品項（修改、刪除前用），同一項物料合成一行。
        /// 物料已經從清單刪掉的，用紀錄上的名稱建一個庫存 0 的代替品（不在 items 裡，改它不影響任何庫存）。
        /// </summary>
        public static List<IssueLine> SlipLines(IEnumerable<StockRecord> records, IReadOnlyCollection<MaterialItem> items, string slipNo) =>
            SlipRecords(records, slipNo).GroupBy(r => r.ItemId).Select(g =>
            {
                var r = g.First();
                var item = FindItem(items, r) ?? new MaterialItem { Id = r.ItemId, Name = r.ItemName, Spec = r.ItemSpec, Unit = r.Unit };
                return new IssueLine(item, g.Sum(x => x.Quantity));
            }).ToList();

        /// <summary>
        /// 改一筆出料的數量，差額加回（或再扣）庫存；這筆和之後同一項物料的「剩多少」也一起平移，紀錄才對得起來。
        /// </summary>
        private static void ChangeQuantity(List<StockRecord> records, IEnumerable<MaterialItem> items, StockRecord record, decimal quantity, DateTime now)
        {
            var back = record.Quantity - quantity;
            record.Quantity = quantity;
            if (back == 0 || FindItem(items, record) is not { } item) return;
            Touch(item, back, now);
            ShiftBalances(records, records.IndexOf(record), item.Id, back);
        }

        private static void ShiftBalances(List<StockRecord> records, int from, string itemId, decimal delta)
        {
            for (int i = from; i < records.Count; i++)
                if (records[i].ItemId == itemId) records[i].Balance += delta;
        }

        /// <summary>檢查能不能刪除（加回後會不會超過數量上限）；找不到單號時回傳 NoLines。</summary>
        public static StockError CheckDeleteSlip(IEnumerable<StockRecord> records, IReadOnlyCollection<MaterialItem> items, string slipNo)
        {
            var lines = SlipLines(records, items, slipNo);
            if (lines.Count == 0) return StockError.NoLines;
            return lines.Any(l => l.Item.Quantity + l.Quantity > QuantityText.Max) ? StockError.TooMuchStock : StockError.None;
        }

        /// <summary>刪除出貨單：每一項的數量加回庫存，紀錄移除。物料已經從清單刪掉的只移除紀錄。</summary>
        public static void DeleteSlip(List<StockRecord> records, IReadOnlyCollection<MaterialItem> items, string slipNo, DateTime now)
        {
            Ensure(CheckDeleteSlip(records, items, slipNo));
            foreach (var r in SlipRecords(records, slipNo)) ChangeQuantity(records, items, r, 0, now);
            records.RemoveAll(r => r.Kind == RecordKind.Out && r.SlipNo == slipNo);
        }

        /// <summary>檢查修改後的內容：規則和出料一樣，但這張單原本拿走的數量也可以用。</summary>
        public static (StockError Error, int Line) CheckEditSlip(IEnumerable<StockRecord> records, IReadOnlyCollection<MaterialItem> items,
            string slipNo, IReadOnlyList<IssueLine> lines, string? taker, string? purpose)
        {
            var before = SlipLines(records, items, slipNo).ToDictionary(l => l.Item.Id);
            var checkedLines = CheckIssue(lines, taker, purpose, item => before.GetValueOrDefault(item.Id)?.Quantity ?? 0);
            if (checkedLines.Error != StockError.None) return checkedLines;
            var after = lines.GroupBy(l => l.Item.Id).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));
            return before.Values.Any(l => l.Item.Quantity + l.Quantity - after.GetValueOrDefault(l.Item.Id) > QuantityText.Max)
                ? (StockError.TooMuchStock, -1) : (StockError.None, -1);
        }

        /// <summary>
        /// 修改出貨單：數量改變、移除或加入品項，都依差額調整庫存；單號不變。
        /// 日期沒改時保留原本的時間。原有品項保留當時的名稱、規格、單位。
        /// </summary>
        public static void EditSlip(List<StockRecord> records, IReadOnlyCollection<MaterialItem> items, string slipNo,
            IReadOnlyList<IssueLine> lines, string taker, string purpose, DateTime date, DateTime now)
        {
            var old = SlipRecords(records, slipNo);
            if (old.Count == 0) throw new InvalidOperationException("找不到出貨單 " + slipNo);
            Ensure(CheckEditSlip(records, items, slipNo, lines, taker, purpose).Error);
            var time = date.Date == old[0].Time.Date ? old[0].Time : DateText.AtNow(date, now);
            var wanted = lines.GroupBy(l => l.Item.Id).Select(g => new IssueLine(g.First().Item, g.Sum(l => l.Quantity))).ToList();

            foreach (var group in old.GroupBy(r => r.ItemId))
            {
                // 同一項物料有兩筆時併到第一筆；先退掉多的那幾筆，再改第一筆，庫存不會中途變成負的
                foreach (var extra in group.Skip(1)) ChangeQuantity(records, items, extra, 0, now);
                ChangeQuantity(records, items, group.First(), wanted.FirstOrDefault(l => l.Item.Id == group.Key)?.Quantity ?? 0, now);
            }

            int insertAt = records.IndexOf(old[^1]) + 1;
            foreach (var (item, qty) in wanted.Where(l => old.All(r => r.ItemId != l.Item.Id)))
            {
                // 新加的品項接在這張單後面；「剩多少」從之後最近一筆同物料的紀錄往回推，沒有的話就是現在的庫存
                var next = records.Skip(insertAt).FirstOrDefault(r => r.ItemId == item.Id);
                var before = next == null ? item.Quantity : next.Balance - (Adds(next.Kind) ? next.Quantity : -next.Quantity);
                records.Insert(insertAt, Ref(new StockRecord { Kind = RecordKind.Out, Quantity = qty, SlipNo = slipNo, Balance = before }, item));
                Touch(item, -qty, now);
                ShiftBalances(records, insertAt, item.Id, -qty);
                insertAt++;
            }

            records.RemoveAll(r => r.Kind == RecordKind.Out && r.SlipNo == slipNo && r.Quantity == 0);
            foreach (var r in SlipRecords(records, slipNo))
            {
                r.Borrower = CategoryService.Normalize(taker);
                r.Purpose = CategoryService.Normalize(purpose);
                r.Time = time;
            }
        }

        /// <summary>
        /// 把紀錄整理成單據：同一個出貨單號的出料合成一張，其他一筆一張。
        /// 最新的在上面；同一時間的，後做的在上面。
        /// </summary>
        public static List<RecordDoc> Documents(IEnumerable<StockRecord> records)
        {
            var groups = new List<List<StockRecord>>();
            var bySlip = new Dictionary<string, List<StockRecord>>();
            foreach (var r in records)
            {
                if (r.Kind == RecordKind.Out && r.SlipNo.Length > 0)
                {
                    if (!bySlip.TryGetValue(r.SlipNo, out var lines))
                    {
                        lines = [];
                        bySlip[r.SlipNo] = lines;
                        groups.Add(lines);
                    }
                    lines.Add(r);
                }
                else
                {
                    groups.Add([r]);
                }
            }
            return groups.Select(g => new RecordDoc(g)).Reverse().OrderByDescending(d => d.Time).ToList();
        }

        /// <summary>
        /// 出貨單分頁：每頁放滿 rowsPerPage 筆才換頁，剩下的放最後一頁。
        /// 回傳每頁的（起始索引, 筆數）；至少一頁，最後一頁至少有一筆（沒有品項時除外）。
        /// </summary>
        public static List<(int Start, int Count)> SlipPages(int lineCount, int rowsPerPage)
        {
            if (rowsPerPage < 1) throw new ArgumentOutOfRangeException(nameof(rowsPerPage));
            var pages = new List<(int, int)>();
            int start = 0, remaining = Math.Max(0, lineCount);
            while (remaining > rowsPerPage)
            {
                pages.Add((start, rowsPerPage));
                start += rowsPerPage;
                remaining -= rowsPerPage;
            }
            pages.Add((start, remaining));
            return pages;
        }

        /// <param name="date">借出日期（只取日期）；null 表示今天。</param>
        /// <param name="due">預計歸還日期；null 表示沒填。不能早於借出日期。</param>
        public static (Loan Loan, StockRecord Record) Lend(MaterialItem item, decimal quantity, string borrower, string? purpose, DateTime now,
            DateTime? date = null, DateTime? due = null)
        {
            Ensure(Check(RecordKind.Lend, item.Quantity, quantity, purpose, borrower));
            var time = DateText.AtNow(date ?? now, now);
            if (due is { } d && d.Date < time.Date) Ensure(StockError.DueBeforeLend);
            Touch(item, -quantity, now);
            var loan = Ref(new Loan
            {
                Borrower = CategoryService.Normalize(borrower), Purpose = CategoryService.Normalize(purpose), Quantity = quantity, LentAt = time,
                DueDate = due?.Date,
            }, item);
            var record = Ref(new StockRecord
            {
                Kind = RecordKind.Lend, Quantity = quantity, Borrower = loan.Borrower, Purpose = loan.Purpose,
                LoanId = loan.Id, Time = time, Balance = item.Quantity,
            }, item);
            return (loan, record);
        }

        /// <summary>
        /// 歸還（可以只還一部分）。物料已經被刪掉時 item 傳 null：只把借出單結清，不加回庫存。
        /// </summary>
        /// <param name="date">歸還日期（只取日期）；null 表示今天。</param>
        public static StockRecord Return(Loan loan, MaterialItem? item, decimal quantity, string? note, DateTime now, DateTime? date = null)
        {
            Ensure(Check(RecordKind.Return, item?.Quantity ?? 0, quantity, note, outstanding: loan.Outstanding));
            var time = DateText.AtNow(date ?? now, now);
            loan.Returned += quantity;
            if (!loan.IsOpen) loan.ReturnedAt = time;
            if (item != null) Touch(item, quantity, now);
            var record = new StockRecord
            {
                ItemId = loan.ItemId, ItemName = item?.Name ?? loan.ItemName, ItemSpec = item?.Spec ?? loan.ItemSpec, Unit = loan.Unit,
                Kind = RecordKind.Return, Quantity = quantity, Borrower = loan.Borrower, Purpose = CategoryService.Normalize(note),
                LoanId = loan.Id, Time = time, Balance = item?.Quantity ?? 0,
            };
            return record;
        }

        /// <summary>
        /// 讓紀錄與借出單重新對上物料：找不到原本的物料時（例如「清空後匯入」換了一批物料），
        /// 改用名稱 + 規格找同一項；還沒還清的借出單順便更新成物料目前的名稱、規格、單位。
        /// </summary>
        public static void Relink(IReadOnlyCollection<MaterialItem> items, IEnumerable<IItemRef> refs)
        {
            var byId = items.GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());
            foreach (var r in refs)
            {
                if (!byId.TryGetValue(r.ItemId, out var item))
                {
                    item = items.FirstOrDefault(i => ExcelService.SameMaterial(i, new MaterialItem { Name = r.ItemName, Spec = r.ItemSpec }));
                    if (item == null) continue;
                    r.ItemId = item.Id;
                }
                if (r is Loan { IsOpen: true })
                {
                    r.ItemName = item.Name;
                    r.ItemSpec = item.Spec;
                    r.Unit = item.Unit;
                }
            }
        }

        /// <summary>每項物料目前借出未還的總數（沒有借出的不在字典裡）。</summary>
        public static Dictionary<string, decimal> Outstanding(IEnumerable<Loan> loans) =>
            loans.Where(l => l.IsOpen).GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.Sum(l => l.Outstanding));

        /// <summary>最近用過、不重複（不分大小寫）的前幾個值（例如用途、借用人），最新的在前。</summary>
        public static List<string> Recent(IEnumerable<StockRecord> records, Func<StockRecord, bool> filter, Func<StockRecord, string> pick, int count = 6)
        {
            var result = new List<string>();
            foreach (var v in records.Where(filter).Reverse().OrderByDescending(r => r.Time).Select(r => CategoryService.Normalize(pick(r))))
            {
                if (v.Length == 0 || result.Any(x => CategoryService.SameName(x, v))) continue;
                result.Add(v);
                if (result.Count == count) break;
            }
            return result;
        }

        public static MaterialItem? FindItem(IEnumerable<MaterialItem> items, IItemRef r) =>
            items.FirstOrDefault(i => i.Id == r.ItemId);
    }
}
