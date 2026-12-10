using System.Globalization;

namespace materials.Services
{
    /// <summary>
    /// 日期欄的文字轉換：顯示成「2026/12/10」；輸入時接受 2026/12/10、2026-12-10、12/10（今年）、
    /// 20261210、1210、「今天」「昨天」，全形數字也可以。
    /// </summary>
    public static class DateText
    {
        public static string Format(DateTime date) => date.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);

        public static bool TryParse(string? text, DateTime today, out DateTime date)
        {
            date = default;
            var s = (text ?? "").Trim().Normalize(System.Text.NormalizationForm.FormKC);
            if (s.Length == 0) return false;
            if (s == "今天") { date = today.Date; return true; }
            if (s == "昨天") { date = today.Date.AddDays(-1); return true; }

            var parts = s.Split('/', '-', '.', ' ');
            if (parts.Length == 1 && parts[0].All(char.IsDigit))
            {
                // 只打數字：8 碼 = 年月日，4 碼 = 今年的月日
                parts = parts[0].Length switch
                {
                    8 => [parts[0][..4], parts[0][4..6], parts[0][6..]],
                    4 => [parts[0][..2], parts[0][2..]],
                    _ => parts,
                };
            }
            if (parts.Any(p => p.Length == 0 || !p.All(char.IsDigit))) return false;

            int year, month, day;
            switch (parts.Length)
            {
                case 3: year = int.Parse(parts[0]); month = int.Parse(parts[1]); day = int.Parse(parts[2]); break;
                case 2: year = today.Year; month = int.Parse(parts[0]); day = int.Parse(parts[1]); break;
                default: return false;
            }
            if (year < 100) year += 2000;
            if (year < 2000 || year > 2100 || month < 1 || month > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)) return false;
            date = new DateTime(year, month, day);
            return true;
        }

        /// <summary>選的日期加上現在的時刻，讓同一天的紀錄仍依先後排序。</summary>
        public static DateTime AtNow(DateTime date, DateTime now) => date.Date + now.TimeOfDay;
    }
}
