using System.Text.Json;
using System.Text.RegularExpressions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.FolderTest.Service;
using CleanArchitectureBase.Application.Questions.Utils;
using CleanArchitectureBase.Domain.Entities;
using CleanArchitectureBase.Domain.Enums;

namespace CleanArchitectureBase.Application.WordLists;

/// <summary>File nhập: cây thư mục, mỗi cấp một thư mục con chứa các bộ thẻ ngôn ngữ</summary>
public class WordListImportFile
{
    /// <summary>Đường dẫn thư mục từ gốc, ví dụ ["TOEIC", "Oxford 3000-5000"]</summary>
    public List<string> FolderPath { get; set; } = new();
    public string From { get; set; } = "en";
    public string To { get; set; } = "vi";
    /// <summary>Trang nguồn của danh sách (lưu vào source.url của thẻ, phải là https)</summary>
    public string? SourceUrl { get; set; }
    public string? SourceTitle { get; set; }
    public List<WordListLevel> Levels { get; set; } = new();
    /// <summary>
    /// true: mỗi Level là một bộ đặt thẳng trong thư mục cuối của FolderPath (không tạo thư mục con theo cấp, không chia phần,
    /// tối đa MaxCardsPerSet từ), thẻ giữ thứ tự như trong danh sách. Dùng cho sách chia theo bài (ví dụ ETS "LC Test 01").
    /// </summary>
    public bool Flat { get; set; }
}

public class WordListLevel
{
    public string Name { get; set; } = string.Empty;
    public List<WordListWord> Words { get; set; } = new();
}

public class WordListWord
{
    public string Word { get; set; } = string.Empty;
    /// <summary>Từ loại theo danh sách gốc (noun, verb, modal verb...)</summary>
    public List<string> Pos { get; set; } = new();
}

public class WordListImportReport
{
    public int FoldersCreated { get; set; }
    public int SetsCreated { get; set; }
    public int CardsAdded { get; set; }
    public int CardsSkipped { get; set; }
    public int LookupNotFound { get; set; }
    public int Untranslated { get; set; }
    /// <summary>Thẻ có sẵn được tra lại và đổi mặt sau (chế độ refresh)</summary>
    public int CardsRefreshed { get; set; }
}

/// <summary>
/// Nhập danh sách từ thành thư mục + bộ thẻ LanguageFlashcard riêng tư của một người (chạy từ dòng lệnh).
/// Chạy lại được: thư mục/bộ trùng tên thì dùng lại, thẻ trùng mặt trước trong bộ thì bỏ qua.
/// Chế độ refresh: thẻ có sẵn mà chưa ai sửa (Version = 1) được tra lại và thay mặt sau, giữ Id (tiến độ ôn tập còn nguyên).
/// </summary>
public partial class WordListImporter
{
    /// <summary>Số câu tối đa mỗi bộ (như giới hạn khi sửa bộ)</summary>
    public const int MaxCardsPerSet = 500;
    private const int LookupConcurrency = 4;

    private static readonly Dictionary<string, string> PosMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["noun"] = "noun", ["verb"] = "verb", ["modal verb"] = "verb", ["auxiliary verb"] = "verb",
        ["linking verb"] = "verb", ["adjective"] = "adj", ["adverb"] = "adv", ["preposition"] = "prep",
        ["conjunction"] = "conj", ["pronoun"] = "pron", ["determiner"] = "det", ["exclamation"] = "intj",
        ["number"] = "num", ["ordinal number"] = "num", ["indefinite article"] = "article",
        ["definite article"] = "article", ["infinitive marker"] = "particle"
    };

    private readonly IApplicationDbContext _db;
    private readonly IDictionaryLookupService _dictionary;
    private readonly ITranslationService _translator;

    public WordListImporter(IApplicationDbContext db, IDictionaryLookupService dictionary, ITranslationService translator)
    {
        _db = db;
        _dictionary = dictionary;
        _translator = translator;
    }

    /// <summary>Chia danh sách theo thứ tự chữ cái thành ít phần nhất có thể, mỗi phần ≤ max, các phần đều nhau</summary>
    public static List<List<WordListWord>> SplitEvenly(IEnumerable<WordListWord> words, int max)
    {
        List<WordListWord> sorted = MergeDuplicates(words)
            .OrderBy(w => w.Word, StringComparer.OrdinalIgnoreCase)
            .ToList();
        List<List<WordListWord>> parts = new();
        if (sorted.Count == 0) return parts;
        int count = (sorted.Count + max - 1) / max;
        int baseSize = sorted.Count / count;
        int extra = sorted.Count % count;
        int index = 0;
        for (int i = 0; i < count; i++)
        {
            int size = baseSize + (i < extra ? 1 : 0);
            parts.Add(sorted.GetRange(index, size));
            index += size;
        }
        return parts;
    }

    /// <summary>Gộp từ trùng (không phân biệt hoa thường, bỏ khoảng trắng hai đầu) và từ loại của chúng, giữ thứ tự lần xuất hiện đầu</summary>
    public static List<WordListWord> MergeDuplicates(IEnumerable<WordListWord> words) =>
        words
            .GroupBy(w => w.Word.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new WordListWord { Word = g.First().Word.Trim(), Pos = g.SelectMany(w => w.Pos).Distinct().ToList() })
            .Where(w => w.Word.Length > 0)
            .ToList();

    public static string SetName(string level, int part, int partCount) =>
        partCount == 1 ? level : $"{level} · Phần {part}";

    public async Task<WordListImportReport> RunAsync(Guid userId, WordListImportFile file, Action<string>? log, CancellationToken ct,
        bool refresh = false)
    {
        if (file.FolderPath.Count == 0) throw new ArgumentException("FolderPath trống");
        WordListImportReport report = new();

        Guid? parent = null;
        foreach (string name in file.FolderPath)
            parent = await EnsureFolderAsync(userId, parent, name, report, ct);

        if (file.Flat)
        {
            Guid folder = parent!.Value;
            foreach (WordListLevel level in file.Levels)
            {
                List<WordListWord> words = MergeDuplicates(level.Words);
                if (words.Count > MaxCardsPerSet)
                    throw new ArgumentException($"{level.Name}: {words.Count} từ, quá {MaxCardsPerSet} từ cho một bộ");
                string description = $"{string.Join(" › ", file.FolderPath)} — {level.Name} ({words.Count} từ)";
                QuestionSet set = await EnsureSetAsync(userId, folder, level.Name, description, report, ct);
                await AddCardsAsync(set, words, file, level.Name, refresh, report, log, ct);
                log?.Invoke($"{level.Name}: {set.QuestionCount} thẻ");
            }
            return report;
        }

        foreach (WordListLevel level in file.Levels)
        {
            Guid levelFolder = await EnsureFolderAsync(userId, parent, level.Name, report, ct);
            List<List<WordListWord>> parts = SplitEvenly(level.Words, MaxCardsPerSet);
            for (int i = 0; i < parts.Count; i++)
            {
                string setName = SetName(level.Name, i + 1, parts.Count);
                string description = $"{string.Join(" › ", file.FolderPath)} — cấp {level.Name}"
                    + (parts.Count > 1 ? $", phần {i + 1}/{parts.Count}" : "") + $" ({parts[i].Count} từ)";
                QuestionSet set = await EnsureSetAsync(userId, levelFolder, setName, description, report, ct);
                await AddCardsAsync(set, parts[i], file, level.Name, refresh, report, log, ct);
                log?.Invoke($"{setName}: {set.QuestionCount} thẻ");
            }
        }
        return report;
    }

    private async Task<Guid> EnsureFolderAsync(Guid userId, Guid? parentId, string name, WordListImportReport report, CancellationToken ct)
    {
        Guid? existing = parentId is null
            ? await _db.FolderUsers
                .Where(fu => fu.UserId == userId && fu.ShareMode == FolderShareMode.Owner
                             && !fu.Folder!.IsDeleted && fu.Folder.ParentId == null && fu.Folder.Name == name)
                .Select(fu => (Guid?)fu.FolderId)
                .FirstOrDefaultAsync(ct)
            : await _db.Folders
                .Where(f => f.ParentId == parentId && !f.IsDeleted && f.Name == name)
                .Select(f => (Guid?)f.Id)
                .FirstOrDefaultAsync(ct);
        if (existing is Guid id) return id;

        Folder folder = new() { Id = Guid.NewGuid(), Name = name, ParentId = parentId };
        _db.Folders.Add(folder);
        if (parentId is null)
            _db.FolderUsers.Add(new FolderUser { UserId = userId, FolderId = folder.Id, ShareMode = FolderShareMode.Owner, IsViewed = true });
        await FolderTree.AddLeafAsync(_db, folder.Id, parentId, ct);
        await _db.SaveChangesAsync(ct);
        report.FoldersCreated++;
        return folder.Id;
    }

    private async Task<QuestionSet> EnsureSetAsync(Guid userId, Guid folderId, string name, string description,
        WordListImportReport report, CancellationToken ct)
    {
        QuestionSet? existing = await _db.FolderQuestionSets
            .Where(x => x.FolderId == folderId && !x.QuestionSet!.IsDeleted && x.QuestionSet.Name == name
                        && x.QuestionSet.QuestionSetUsers.Any(u => u.UserId == userId && u.ShareMode == QuestionSetUserShareMode.Owner))
            .Select(x => x.QuestionSet!)
            .FirstOrDefaultAsync(ct);
        if (existing != null) return existing;

        QuestionSet set = new()
        {
            Id = Guid.NewGuid(),
            Name = name,
            Description = description,
            VisibilityMode = QuestionSetVisibilityMode.Private,
            QuestionCount = 0
        };
        _db.QuestionSets.Add(set);
        _db.QuestionSetUsers.Add(new QuestionSetUser { UserId = userId, QuestionSetId = set.Id, ShareMode = QuestionSetUserShareMode.Owner });
        _db.FolderQuestionSets.Add(new FolderQuestionSet { FolderId = folderId, QuestionSetId = set.Id });
        await _db.SaveChangesAsync(ct);
        report.SetsCreated++;
        return set;
    }

    private async Task AddCardsAsync(QuestionSet set, List<WordListWord> words, WordListImportFile file, string level,
        bool refresh, WordListImportReport report, Action<string>? log, CancellationToken ct)
    {
        List<Question> current = await _db.Questions
            .Where(q => q.QuestionSetId == set.Id && !q.IsDeleted)
            .ToListAsync(ct);
        HashSet<string> fronts = new(current.Select(q => q.QuestionText ?? string.Empty), StringComparer.OrdinalIgnoreCase);
        int order = current.Count == 0 ? 0 : current.Max(q => q.Order) + 1;

        List<WordListWord> todo = words.Where(w => !fronts.Contains(w.Word)).ToList();
        report.CardsSkipped += words.Count - todo.Count;

        // Version = 1: chưa ai sửa từ lúc nhập. Thẻ người dùng đã sửa thì giữ nguyên.
        Dictionary<string, WordListWord> listed = words
            .GroupBy(w => w.Word, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        List<Question> stale = refresh
            ? current.Where(q => q.Type == QuestionType.LanguageFlashcard && q.Version == 1 && listed.ContainsKey(q.QuestionText ?? string.Empty)).ToList()
            : new();
        List<WordListWord> lookups = todo.Concat(stale.Select(q => listed[q.QuestionText!])).ToList();

        using SemaphoreSlim gate = new(LookupConcurrency);
        int done = 0;
        QTypeLanguageFlashcard[] cards = await Task.WhenAll(lookups.Select(async w =>
        {
            await gate.WaitAsync(ct);
            try
            {
                QTypeLanguageFlashcard card = await BuildCardAsync(w, file, level, report, ct);
                int n = Interlocked.Increment(ref done);
                if (n % 100 == 0) log?.Invoke($"  {set.Name}: đã tra {n}/{lookups.Count}");
                return card;
            }
            finally
            {
                gate.Release();
            }
        }));

        for (int i = 0; i < todo.Count; i++)
        {
            if (set.QuestionCount >= MaxCardsPerSet) break;
            _db.Questions.Add(new Question
            {
                Id = Guid.NewGuid(),
                QuestionSetId = set.Id,
                Type = QuestionType.LanguageFlashcard,
                QuestionText = todo[i].Word,
                TextFormat = TextFormat.PlainText,
                Score = 1,
                Order = order++,
                DataJson = JsonSerializer.Serialize(cards[i])
            });
            set.QuestionCount += 1;
            report.CardsAdded++;
        }
        for (int i = 0; i < stale.Count; i++)
        {
            string json = JsonSerializer.Serialize(cards[todo.Count + i]);
            if (json == stale[i].DataJson) continue;
            stale[i].DataJson = json;
            report.CardsRefreshed++;
        }
        await _db.SaveChangesAsync(ct);
    }

    private async Task<QTypeLanguageFlashcard> BuildCardAsync(WordListWord word, WordListImportFile file, string level,
        WordListImportReport report, CancellationToken ct)
    {
        QTypeLanguageFlashcard card = new()
        {
            Lang = new QFlashcardLang { From = file.From, To = file.To },
            Source = FlashcardNormalizer.IsHttpsUrl(file.SourceUrl) && !string.IsNullOrWhiteSpace(file.SourceUrl)
                ? new QFlashcardSource { Url = file.SourceUrl, Title = $"{file.SourceTitle ?? "Word list"} · {level} · {string.Join(", ", word.Pos)}" }
                : null
        };

        DictionaryLookupResult lookup = await _dictionary.LookupAsync(word.Word, file.From, ct);
        // Lỗi tạm thời của dịch vụ tra từ: thử lại vài lần trước khi bỏ qua
        for (int attempt = 1; lookup.Status == "error" && attempt <= 3; attempt++)
        {
            await Task.Delay(TimeSpan.FromSeconds(2 * attempt), ct);
            lookup = await _dictionary.LookupAsync(word.Word, file.From, ct);
        }
        if (lookup.Entry != null)
        {
            card.Back.Phonetic = lookup.Entry.Phonetic;
            card.Back.AudioUrl = lookup.Entry.AudioUrl;
            card.Back.Meanings = PreferListedPos(lookup.Entry.Meanings, word.Pos);
        }
        else
        {
            report.LookupNotFound++;
        }
        card.Lookup = new QFlashcardLookup { Provider = _dictionary.Provider, Status = lookup.Status };

        // Có bản dịch theo từ loại thì gắn vào đúng nghĩa cùng từ loại: "book" động từ không nhận "sách"
        IReadOnlyDictionary<string, string>? byPos = await _translator.TranslateByPosAsync(word.Word, file.From, file.To, ct);
        if (!AttachByPos(card.Back.Meanings, byPos))
        {
            string? text = await _translator.TranslateAsync(word.Word, file.From, file.To, ct);
            bool unchanged = string.Equals(text?.Trim(), word.Word, StringComparison.OrdinalIgnoreCase) && card.Back.Meanings.Count == 0;
            if (!string.IsNullOrWhiteSpace(text) && !unchanged)
            {
                if (card.Back.Meanings.Count == 0)
                    card.Back.Meanings.Add(new QFlashcardMeaning { Pos = word.Pos.Select(MapPos).FirstOrDefault() });
                card.Back.Meanings[0].Translation = text;
            }
            else
            {
                report.Untranslated++;
            }
        }

        List<string> errors = FlashcardNormalizer.Validate(card);
        if (errors.Count > 0)
        {
            // Dữ liệu tra được không hợp lệ (hiếm): giữ thẻ nháp chỉ có mặt trước
            card.Back = new QFlashcardBack();
        }
        return FlashcardNormalizer.Normalize(card);
    }

    /// <summary>
    /// Gắn bản dịch của mỗi từ loại vào nghĩa ĐẦU TIÊN cùng từ loại. Trả false (không gắn gì) khi không nghĩa nào khớp,
    /// để người gọi dùng bản dịch chung.
    /// </summary>
    public static bool AttachByPos(List<QFlashcardMeaning> meanings, IReadOnlyDictionary<string, string>? byPos)
    {
        if (byPos == null || byPos.Count == 0) return false;
        HashSet<string> used = new(StringComparer.OrdinalIgnoreCase);
        foreach (QFlashcardMeaning meaning in meanings)
        {
            if (meaning.Pos == null || used.Contains(meaning.Pos) || !byPos.TryGetValue(meaning.Pos, out string? text)) continue;
            meaning.Translation = text;
            used.Add(meaning.Pos);
        }
        return used.Count > 0;
    }

    private static string? MapPos(string pos) => PosMap.TryGetValue(pos.Trim(), out string? mapped) ? mapped : null;

    /// <summary>
    /// Đưa các nghĩa có từ loại nằm trong danh sách gốc lên trước; trong mỗi phần, nghĩa dạng biến đổi ("plural of pan",
    /// "past participle of rin") xuống sau nghĩa gốc: danh sách từ là từ gốc nên "pen", "run" phải mở đầu bằng nghĩa của chính nó.
    /// Từ chỉ có nghĩa dạng biến đổi ("could" -> "simple past of can") giữ nguyên.
    /// </summary>
    public static List<QFlashcardMeaning> PreferListedPos(List<QFlashcardMeaning> meanings, List<string> listedPos)
    {
        HashSet<string> wanted = new(listedPos.Select(MapPos).Where(p => p != null).Select(p => p!), StringComparer.OrdinalIgnoreCase);
        return meanings
            .Select((m, i) => (m, i))
            .OrderBy(x => wanted.Count == 0 || (x.m.Pos != null && wanted.Contains(x.m.Pos)) ? 0 : 1)
            .ThenBy(x => FormOfDefinition().IsMatch(x.m.Definition ?? string.Empty) ? 1 : 0)
            .ThenBy(x => x.i)
            .Select(x => x.m)
            .ToList();
    }

    /// <summary>Gloss của nghĩa dạng biến đổi trong Wiktionary: "simple past and past participle of read", "plural of datum"...</summary>
    [GeneratedRegex(@"^(simple past|past participle|present participle|past tense|plural|third-person singular|comparative|superlative|agent noun|alternative form|alternative spelling|obsolete form|archaic form|obsolete spelling|archaic spelling|nonstandard form|misspelling|eye dialect|pronunciation spelling)[^.]* of ", RegexOptions.IgnoreCase)]
    private static partial Regex FormOfDefinition();
}
