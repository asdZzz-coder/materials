using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using materials.Models;

namespace materials.Services
{
    /// <summary>出貨單編輯畫面上的一行（還沒檢查的文字）。</summary>
    public record ManualLineInput(string Name, string Spec, string QuantityText, string Unit, string Note);

    /// <summary>slips.json 的內容。</summary>
    public class ManualSlipData
    {
        public List<ManualSlip> Slips { get; set; } = new();

        /// <summary>出貨單用過的單位，最近用的在前；v1.3.0 的存檔沒有這個欄位時為 null，由 Load 從現有的單補上。</summary>
        public List<string>? Units { get; set; }
    }

    /// <summary>
    /// 另外開的出貨單：檢查、編號、搜尋與存檔。
    /// 存在 slips.json（和 materials.json 同一個資料夾，但是不同檔案），不扣庫存、不記到出入紀錄，
    /// 也不會被匯出 Excel 或「刪除全部」影響。
    /// </summary>
    public static class ManualSlipService
    {
        public const string FileName = "slips.json";
        public const int MaxTextLength = 100;
        public const int MaxSlipNoLength = 30;

        /// <summary>單號開頭的字母，跟出料的出貨單號（20261210-001）分開，不會撞號。</summary>
        public const string Prefix = "M";

        private static string FilePath => Path.Combine(DataStore.DataDirectory, FileName);

        private static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        /// <summary>最多記住幾個用過的單位（太久沒用的會被擠掉）。</summary>
        public const int MaxUnits = 20;

        /// <summary>新的一行預設的數量。</summary>
        public const string DefaultQuantity = "1";

        public static ManualSlipData Load() => Load(FilePath);

        public static void Save(ManualSlipData data) => Save(FilePath, data);

        internal static ManualSlipData Load(string path)
        {
            if (!File.Exists(path)) return new() { Units = new() };
            ManualSlipData? data;
            try
            {
                data = JsonSerializer.Deserialize<ManualSlipData>(File.ReadAllText(path), Options);
            }
            catch (JsonException)
            {
                // 檔案損毀：備份後以空清單開始，不覆蓋原檔
                File.Move(path, path + ".corrupt-" + DateTime.Now.ToString("yyyyMMddHHmmss"));
                return new() { Units = new() };
            }
            data ??= new();
            data.Slips = data.Slips?.Where(s => s != null).ToList() ?? new();
            // 舊存檔沒有記單位：從現有的單（新的先）整理出來
            data.Units = data.Units == null
                ? CleanUnits(data.Slips.OrderByDescending(s => s.UpdatedAt).SelectMany(s => s.Lines.Select(l => l.Unit)))
                : CleanUnits(data.Units);
            return data;
        }

        internal static void Save(string path, ManualSlipData data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(data, Options));
            File.Move(tmp, path, overwrite: true);
        }

        /// <summary>去掉空白、重複（不分大小寫，留前面的），最多 MaxUnits 個。</summary>
        public static List<string> CleanUnits(IEnumerable<string?>? units)
        {
            var result = new List<string>();
            foreach (var u in units ?? [])
            {
                var n = Clean(u);
                if (n.Length == 0 || n.Length > MaxTextLength || result.Any(x => CategoryService.SameName(x, n))) continue;
                result.Add(n);
                if (result.Count == MaxUnits) break;
            }
            return result;
        }

        /// <summary>存一張單時，把它用到的單位移到最前面（照品項順序）。</summary>
        public static List<string> RememberUnits(IEnumerable<string> used, IEnumerable<ManualSlipLine> lines) =>
            CleanUnits(lines.Select(l => l.Unit).Concat(used));

        /// <summary>單位選單要列的內容：用過的單位，和還沒用過的預設單位（物料資料裡的，只讀不改）。</summary>
        public static (List<string> Used, List<string> Presets) UnitChoices(IEnumerable<string> used, IEnumerable<string> presets)
        {
            var u = CleanUnits(used);
            var p = presets.Select(Clean).Where(x => x.Length > 0 && !u.Any(y => CategoryService.SameName(y, x)))
                           .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return (u, p);
        }

        /// <summary>整行沒寫東西（數量是空的或還是預設的 1 也算），存的時候略過。</summary>
        public static bool IsBlank(ManualLineInput r) =>
            Clean(r.Name).Length + Clean(r.Spec).Length + Clean(r.Unit).Length + Clean(r.Note).Length == 0 &&
            (Clean(r.QuantityText).Length == 0 || Clean(r.QuantityText) == DefaultQuantity);

        /// <summary>下一個單號：M + 日期 + 當天流水號，例如 M20261218-001。</summary>
        public static string NextSlipNo(IEnumerable<ManualSlip> slips, DateTime date)
        {
            var prefix = Prefix + date.ToString("yyyyMMdd") + "-";
            int last = slips.Where(s => s.SlipNo.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                            .Select(s => int.TryParse(s.SlipNo[prefix.Length..], out var n) ? n : 0)
                            .DefaultIfEmpty(0).Max();
            return prefix + (last + 1).ToString("000");
        }

        /// <summary>
        /// 檢查編輯畫面的品項：整行空白的略過；有寫東西的一定要有品名和大於 0 的數量。
        /// 有問題時回傳錯誤訊息與第幾行（從 0 算，-1 表示不是某一行的問題）。
        /// </summary>
        public static (List<ManualSlipLine> Lines, string? Error, int Row) ParseLines(IReadOnlyList<ManualLineInput> rows)
        {
            var lines = new List<ManualSlipLine>();
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                string name = Clean(r.Name), spec = Clean(r.Spec), qty = Clean(r.QuantityText), unit = Clean(r.Unit), note = Clean(r.Note);
                if (IsBlank(r)) continue;

                var label = name.Length > 0 ? $"第 {i + 1} 行（{name}）" : $"第 {i + 1} 行";
                if (name.Length == 0) return (lines, $"{label}還沒寫品名。", i);
                if (name.Length > MaxTextLength || spec.Length > MaxTextLength || unit.Length > MaxTextLength || note.Length > MaxTextLength)
                    return (lines, $"{label}的文字太長了，每一格最多 {MaxTextLength} 個字。", i);
                if (!QuantityText.TryParse(qty, out var q))
                    return (lines, $"{label}的數量看不懂，請輸入正數（可以有小數，例如 0.5）。", i);
                if (q <= 0) return (lines, $"{label}的數量要大於 0。", i);

                lines.Add(new ManualSlipLine { Name = name, Spec = spec, Quantity = q, Unit = unit, Note = note });
            }
            if (lines.Count == 0) return (lines, "請至少填一項品項（品名和數量）。", -1);
            return (lines, null, -1);
        }

        /// <summary>檢查單號：不能空白、不能太長、不能跟其他張重複（editingId 是正在改的那張，跟自己不算重複）。</summary>
        public static string? CheckSlipNo(string? slipNo, IEnumerable<ManualSlip> slips, string? editingId)
        {
            var no = Clean(slipNo);
            if (no.Length == 0) return "請填出貨單號。";
            if (no.Length > MaxSlipNoLength) return $"出貨單號最多 {MaxSlipNoLength} 個字。";
            if (slips.Any(s => s.Id != editingId && string.Equals(s.SlipNo.Trim(), no, StringComparison.OrdinalIgnoreCase)))
                return $"單號「{no}」已經用過了，請換一個。";
            return null;
        }

        /// <summary>依關鍵字找（單號、領料人、用途、備註、品名、規格），新的在上面。</summary>
        public static List<ManualSlip> Search(IEnumerable<ManualSlip> slips, string? keyword)
        {
            var k = Clean(keyword);
            bool Has(string s) => s.Contains(k, StringComparison.OrdinalIgnoreCase);
            return slips.Where(s => k.Length == 0 || Has(s.SlipNo) || Has(s.Taker) || Has(s.Purpose) || Has(s.Note) ||
                                    s.Lines.Any(l => Has(l.Name) || Has(l.Spec) || Has(l.Note)))
                        .OrderByDescending(s => s.Date).ThenByDescending(s => s.UpdatedAt)
                        .ToList();
        }

        /// <summary>複製一張：品項、領料人、用途、備註都一樣，日期改成 date、換新單號。</summary>
        public static ManualSlip CopyOf(ManualSlip source, IEnumerable<ManualSlip> slips, DateTime date) => new()
        {
            SlipNo = NextSlipNo(slips, date),
            Date = date.Date,
            Taker = source.Taker,
            Purpose = source.Purpose,
            Note = source.Note,
            Lines = source.Lines.Select(l => new ManualSlipLine
            {
                Name = l.Name, Spec = l.Spec, Quantity = l.Quantity, Unit = l.Unit, Note = l.Note,
            }).ToList(),
            UpdatedAt = DateTime.Now,
        };

        private static string Clean(string? s) => (s ?? "").Trim();
    }
}
