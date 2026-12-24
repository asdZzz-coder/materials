using System.Text.Json.Serialization;
using materials.Services;

namespace materials.Models
{
    /// <summary>出入庫動作：入庫、出料（要寫誰拿走、用在哪裡，可印出貨單）、借出（要寫借給誰）、歸還。</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<RecordKind>))]
    public enum RecordKind { In, Out, Lend, Return }

    /// <summary>紀錄與借出單共用：指向哪一項物料，並另存當時的名稱、規格、單位。</summary>
    public interface IItemRef
    {
        string ItemId { get; set; }
        string ItemName { get; set; }
        string ItemSpec { get; set; }
        string Unit { get; set; }
    }

    /// <summary>
    /// 一筆出入庫紀錄。只有出貨單可以事後修改或刪除（StockService.EditSlip / DeleteSlip，庫存會跟著調整），其他只增不改。物料之後改名或被刪掉，紀錄仍保留當時的名稱看得懂。
    /// </summary>
    public class StockRecord : IItemRef
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string ItemId { get; set; } = "";
        public string ItemName { get; set; } = "";
        public string ItemSpec { get; set; } = "";
        public string Unit { get; set; } = "";
        public RecordKind Kind { get; set; }
        public decimal Quantity { get; set; }

        /// <summary>出料：用在哪裡；借出：用途；入庫 / 歸還：說明。</summary>
        public string Purpose { get; set; } = "";

        /// <summary>借出 / 歸還：借用人；出料：領料人（誰拿走）。</summary>
        public string Borrower { get; set; } = "";

        /// <summary>出料：出貨單號，同一張出貨單的每一項都一樣；其他動作為空字串。</summary>
        public string SlipNo { get; set; } = "";

        /// <summary>借出 / 歸還：對應的借出單。</summary>
        public string LoanId { get; set; } = "";

        public DateTime Time { get; set; } = DateTime.Now;

        /// <summary>這筆動作之後的庫存數量。</summary>
        public decimal Balance { get; set; }

        // ---------- 僅供畫面使用，不存檔 ----------

        [JsonIgnore]
        public string KindDisplay => StockService.KindName(Kind);

        /// <summary>例如「+5 包」「−2 包」：入庫、歸還是加，出料、借出是減。</summary>
        [JsonIgnore]
        public string QuantityDisplay =>
            (StockService.Adds(Kind) ? "+" : "−") + (QuantityText.Format(Quantity) + " " + Unit.Trim()).Trim();

        [JsonIgnore]
        public string ItemDisplay => StockService.ItemDisplay(ItemName, ItemSpec);

        /// <summary>第二行說明，例如「借給 小王 · 會議用」「領料人 小王 · 用在：3F 印表機 · 單號 20261210-001」。</summary>
        [JsonIgnore]
        public string Detail
        {
            get
            {
                var parts = new List<string>();
                if (Borrower.Trim().Length > 0)
                    parts.Add(Kind switch { RecordKind.Return => "歸還人 ", RecordKind.Out => "領料人 ", _ => "借給 " } + Borrower.Trim());
                if (Purpose.Trim().Length > 0) parts.Add((Kind == RecordKind.Out ? "用在：" : "") + Purpose.Trim().ReplaceLineEndings(" "));
                if (SlipNo.Length > 0) parts.Add("單號 " + SlipNo);
                return string.Join(" · ", parts);
            }
        }

        [JsonIgnore]
        public bool HasSlip => SlipNo.Length > 0;

        [JsonIgnore]
        public string TimeDisplay => Time.ToString("yyyy/MM/dd HH:mm");

        [JsonIgnore]
        public string BalanceDisplay => "剩 " + (QuantityText.Format(Math.Max(0, Balance)) + " " + Unit.Trim()).Trim();
    }

    /// <summary>借出單：借出時建立，歸還到數量全部還清為止（可以分次還）。</summary>
    public class Loan : IItemRef
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string ItemId { get; set; } = "";
        public string ItemName { get; set; } = "";
        public string ItemSpec { get; set; } = "";
        public string Unit { get; set; } = "";
        public string Borrower { get; set; } = "";
        public string Purpose { get; set; } = "";
        public decimal Quantity { get; set; }
        public decimal Returned { get; set; }
        public DateTime LentAt { get; set; } = DateTime.Now;

        /// <summary>預計歸還日期（只看日期）；沒填為 null。</summary>
        public DateTime? DueDate { get; set; }

        /// <summary>全部還清的時間；還沒還清為 null。</summary>
        public DateTime? ReturnedAt { get; set; }

        // ---------- 僅供畫面使用，不存檔 ----------

        [JsonIgnore]
        public decimal Outstanding => Math.Max(0, Quantity - Returned);

        [JsonIgnore]
        public bool IsOpen => Outstanding > 0;

        /// <summary>還沒還清、而且已經過了預計歸還日。</summary>
        [JsonIgnore]
        public bool IsOverdue => IsOpen && DueDate is { } due && due.Date < DateTime.Today;

        /// <summary>例如「預計 2026/12/20 歸還（還有 3 天）」「已逾期 2 天」；沒填預計日期為空字串。</summary>
        [JsonIgnore]
        public string DueDisplay => IsOpen ? StockService.DueText(DueDate, DateTime.Today) : "";

        [JsonIgnore]
        public string ItemDisplay => StockService.ItemDisplay(ItemName, ItemSpec);

        /// <summary>例如「未還 2 / 借 3 盒」或「借 3 盒」。</summary>
        [JsonIgnore]
        public string QuantityDisplay
        {
            get
            {
                var unit = Unit.Trim();
                var total = (QuantityText.Format(Quantity) + " " + unit).Trim();
                return Returned > 0 && IsOpen ? $"未還 {QuantityText.Format(Outstanding)} / 借 {total}" : $"借 {total}";
            }
        }

        [JsonIgnore]
        public string OutstandingDisplay => (QuantityText.Format(Outstanding) + " " + Unit.Trim()).Trim();

        [JsonIgnore]
        public string Detail
        {
            get
            {
                var parts = new List<string> { $"借給 {Borrower.Trim()}", $"{LentAt:yyyy/MM/dd} 借出（{StockService.DaysAgo(LentAt, DateTime.Now)}）" };
                if (DueDisplay.Length > 0) parts.Add(DueDisplay);
                if (Purpose.Trim().Length > 0) parts.Add(Purpose.Trim().ReplaceLineEndings(" "));
                return string.Join(" · ", parts);
            }
        }

        public override string ToString() => $"{ItemDisplay} {Borrower}";
    }

    /// <summary>出貨單上的一行（備註只有另外開的出貨單會填）。</summary>
    public record SlipLine(string Name, string Spec, decimal Quantity, string Unit, string Note = "");

    /// <summary>一張出貨單（一次出料，或另外開的出貨單）：單號、日期、領料人、用途、品項與整張單的備註。</summary>
    public record IssueSlip(string SlipNo, DateTime Date, string Taker, string Purpose, IReadOnlyList<SlipLine> Lines, string Note = "");

    /// <summary>
    /// 出入紀錄畫面的一張單據：同一個出貨單號的出料合成一張，其他動作（入庫、借出、歸還、舊版沒有單號的出料）一筆一張。
    /// 只供畫面使用，不存檔。
    /// </summary>
    public sealed class RecordDoc : System.ComponentModel.INotifyPropertyChanged
    {
        private bool _isExpanded;

        public RecordDoc(IReadOnlyList<StockRecord> lines)
        {
            if (lines.Count == 0) throw new ArgumentException("單據至少要有一筆紀錄", nameof(lines));
            Lines = lines;
        }

        /// <summary>單據裡的每一筆紀錄（依出料時的順序）。</summary>
        public IReadOnlyList<StockRecord> Lines { get; }

        private StockRecord First => Lines[0];
        public RecordKind Kind => First.Kind;
        public string KindDisplay => First.KindDisplay;
        public string SlipNo => First.SlipNo;
        public bool HasSlip => SlipNo.Length > 0;
        public DateTime Time => First.Time;

        /// <summary>第一行：出貨單顯示單號，其他顯示物料名稱。</summary>
        public string Title => HasSlip ? $"出貨單 {SlipNo}" : First.ItemDisplay;

        /// <summary>出貨單的品項摘要，例如「A4 影印紙 2 包、原子筆 10 支」；其他單據為空字串。</summary>
        public string ItemsSummary => HasSlip
            ? string.Join("、", Lines.Select(l => $"{l.ItemName.Trim()} {QuantityText.Format(l.Quantity)} {l.Unit.Trim()}".Trim()))
            : "";

        /// <summary>誰、用在哪裡（出貨單的單號已經在標題，不再重複）。</summary>
        public string Detail
        {
            get
            {
                if (!HasSlip) return First.Detail;
                var parts = new List<string>();
                if (First.Borrower.Trim().Length > 0) parts.Add("領料人 " + First.Borrower.Trim());
                if (First.Purpose.Trim().Length > 0) parts.Add("用在：" + First.Purpose.Trim().ReplaceLineEndings(" "));
                return string.Join(" · ", parts);
            }
        }

        /// <summary>右邊的大字：出貨單是「共 N 項」，其他是「+5 包」這類數量。</summary>
        public string QuantityDisplay => HasSlip ? $"共 {Lines.Count} 項" : First.QuantityDisplay;

        /// <summary>右邊的小字：時間（單筆的再加上動作後的庫存）。</summary>
        public string SubDisplay => HasSlip ? First.TimeDisplay : $"{First.TimeDisplay} · {First.BalanceDisplay}";

        /// <summary>出貨單是否展開明細。</summary>
        public bool IsExpanded
        {
            get => _isExpanded;
            set
            {
                if (_isExpanded == value) return;
                _isExpanded = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(IsExpanded)));
            }
        }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

        public override string ToString() => Title;
    }
}
