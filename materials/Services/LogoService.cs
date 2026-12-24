using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace materials.Services
{
    /// <summary>一個可以印在出貨單左上角的 LOGO；圖檔另外複製一份存在 logos 資料夾。</summary>
    public class LogoEntry
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "";

        /// <summary>logos 資料夾裡的檔名（Id + 副檔名）。</summary>
        public string FileName { get; set; } = "";
    }

    /// <summary>logos.json 的內容。</summary>
    public class LogoData
    {
        public List<LogoEntry> Logos { get; set; } = new();

        /// <summary>出貨單目前選用的 LOGO；null 表示不印。</summary>
        public string? SelectedId { get; set; }

        public LogoEntry? Selected() => Logos.FirstOrDefault(l => l.Id == SelectedId);
    }

    /// <summary>
    /// 出貨單的 LOGO 清單。新增時把圖檔複製到 %AppData%\MaterialsKeeper\logos，原本的檔案之後搬走或刪掉都沒關係；
    /// 清單存在同一個資料夾的 logos.json，跟物料資料分開。
    /// </summary>
    public static class LogoService
    {
        public const string FileName = "logos.json";
        public const int MaxNameLength = 40;
        public const long MaxFileBytes = 10 * 1024 * 1024;
        public static readonly IReadOnlyList<string> Extensions = [".svg", ".png"];

        public static readonly string DefaultFolder = Path.Combine(DataStore.DataDirectory, "logos");

        private static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        public static LogoData Load() => Load(DefaultFolder);

        public static void Save(LogoData data) => Save(DefaultFolder, data);

        public static string PathOf(LogoEntry logo) => PathOf(DefaultFolder, logo);

        // 只取檔名：就算 logos.json 被改成別的路徑，也只會讀寫 logos 資料夾裡的檔案
        internal static string PathOf(string folder, LogoEntry logo) => Path.Combine(folder, Path.GetFileName(logo.FileName));

        internal static LogoData Load(string folder)
        {
            var path = Path.Combine(folder, FileName);
            if (!File.Exists(path)) return new();
            LogoData? data;
            try
            {
                data = JsonSerializer.Deserialize<LogoData>(File.ReadAllText(path), Options);
            }
            catch (JsonException)
            {
                // 檔案損毀：備份後以空清單開始，不覆蓋原檔
                File.Move(path, path + ".corrupt-" + DateTime.Now.ToString("yyyyMMddHHmmss"));
                return new();
            }
            data ??= new();
            data.Logos = data.Logos?.Where(l => l != null && !string.IsNullOrWhiteSpace(l.FileName)).ToList() ?? new();
            return data;
        }

        internal static void Save(string folder, LogoData data)
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, FileName);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(data, Options));
            File.Move(tmp, path, overwrite: true);
        }

        public static bool IsSupported(string path) => Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

        /// <summary>檢查檔案格式和大小；沒問題回傳 null，否則回傳要顯示的訊息。</summary>
        public static string? Validate(string path)
        {
            if (!IsSupported(path)) return "只能用 SVG 或 PNG 檔。";
            if (new FileInfo(path).Length > MaxFileBytes) return $"檔案太大，最多 {MaxFileBytes / 1024 / 1024} MB。";
            return null;
        }

        /// <summary>用檔名當 LOGO 名稱；跟清單裡的重複時加上 (2)、(3)…</summary>
        public static string NameFor(string path, IEnumerable<LogoEntry> logos)
        {
            var name = CategoryService.Normalize(Path.GetFileNameWithoutExtension(path));
            if (name.Length == 0) name = "LOGO";
            if (name.Length > MaxNameLength) name = name[..MaxNameLength];
            var result = name;
            for (int n = 2; logos.Any(l => CategoryService.SameName(l.Name, result)); n++) result = $"{name} ({n})";
            return result;
        }

        public static LogoEntry Add(LogoData data, string sourcePath) => Add(DefaultFolder, data, sourcePath);

        /// <summary>複製圖檔、加進清單並存檔；新加的直接設為選用。存檔失敗時清單和資料夾都會還原。</summary>
        internal static LogoEntry Add(string folder, LogoData data, string sourcePath)
        {
            var logo = new LogoEntry { Name = NameFor(sourcePath, data.Logos) };
            logo.FileName = logo.Id + Path.GetExtension(sourcePath).ToLowerInvariant();
            var before = data.SelectedId;
            Directory.CreateDirectory(folder);
            var target = PathOf(folder, logo);
            try
            {
                File.Copy(sourcePath, target);
                File.SetAttributes(target, FileAttributes.Normal); // 來源是唯讀檔時，之後才刪得掉
                data.Logos.Add(logo);
                data.SelectedId = logo.Id;
                Save(folder, data);
            }
            catch
            {
                data.Logos.Remove(logo);
                data.SelectedId = before;
                TryDelete(target);
                throw;
            }
            return logo;
        }

        public static void Remove(LogoData data, LogoEntry logo) => Remove(DefaultFolder, data, logo);

        /// <summary>從清單移除並存檔，再刪掉 logos 資料夾裡的複本；正在選用的被刪掉時改成不印 LOGO。</summary>
        internal static void Remove(string folder, LogoData data, LogoEntry logo)
        {
            int index = data.Logos.IndexOf(logo);
            if (index < 0) return;
            var before = data.SelectedId;
            data.Logos.RemoveAt(index);
            if (data.SelectedId == logo.Id) data.SelectedId = null;
            try
            {
                Save(folder, data);
            }
            catch
            {
                data.Logos.Insert(index, logo);
                data.SelectedId = before;
                throw;
            }
            TryDelete(PathOf(folder, logo));
        }

        private static void TryDelete(string path)
        {
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* 留著一個沒用到的圖檔不影響使用 */ }
        }
    }
}
