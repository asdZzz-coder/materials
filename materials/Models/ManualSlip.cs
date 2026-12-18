using System.Text.Json.Serialization;
using materials.Services;

namespace materials.Models
{
    /// <summary>另外開的出貨單上的一行：品項全部自己打，跟物料清單沒有關聯。</summary>
    public class ManualSlipLine
    {
        public string Name { get; set; } = "";
        public string Spec { get; set; } = "";
        public decimal Quantity { get; set; }
        public string Unit { get; set; } = "";
        public string Note { get; set; } = "";
    }

    /// <summary>
    /// 另外開的出貨單（主畫面「出貨單」）：不扣庫存、不記到出入紀錄，
    /// 另外存在 slips.json，跟物料資料（materials.json）分開。
    /// </summary>
    public class ManualSlip
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string SlipNo { get; set; } = "";
        public DateTime Date { get; set; } = DateTime.Today;

        /// <summary>領料人（收貨的人）。</summary>
        public string Taker { get; set; } = "";
        public string Purpose { get; set; } = "";

        /// <summary>整張單的備註，印在簽名欄上方的備註格。</summary>
        public string Note { get; set; } = "";
        public List<ManualSlipLine> Lines { get; set; } = new();

        /// <summary>最後儲存的時間。</summary>
        public DateTime UpdatedAt { get; set; } = DateTime.Now;

        [JsonIgnore]
        public string Title => $"出貨單 {SlipNo}";

        /// <summary>品項摘要，例如「延長線 2 條、束帶 1 包」。</summary>
        [JsonIgnore]
        public string ItemsSummary => string.Join("、",
            Lines.Select(l => $"{l.Name.Trim()} {QuantityText.Format(l.Quantity)} {l.Unit.Trim()}".Trim()));

        [JsonIgnore]
        public string Detail
        {
            get
            {
                var parts = new List<string>();
                if (Taker.Trim().Length > 0) parts.Add("領料人 " + Taker.Trim());
                if (Purpose.Trim().Length > 0) parts.Add("用在：" + Purpose.Trim().ReplaceLineEndings(" "));
                if (Note.Trim().Length > 0) parts.Add("備註：" + Note.Trim().ReplaceLineEndings(" "));
                return string.Join(" · ", parts);
            }
        }

        [JsonIgnore]
        public string CountDisplay => $"共 {Lines.Count} 項";

        [JsonIgnore]
        public string DateDisplay => Date.ToString("yyyy/MM/dd");

        /// <summary>轉成列印用的出貨單（版面和出料的出貨單一樣）。</summary>
        public IssueSlip ToSlip() => new(SlipNo, Date, Taker, Purpose,
            Lines.Select(l => new SlipLine(l.Name, l.Spec, l.Quantity, l.Unit, l.Note)).ToList(), Note);

        public override string ToString() => Title;
    }
}
