using System.Text.Json;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.WordLists;
using CleanArchitectureBase.Domain.Entities;
using CleanArchitectureBase.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.WordLists;

public class WordListImporterTests : BaseTestFixture
{
    private sealed class FakeDictionary : IDictionaryLookupService
    {
        public string Provider => "fake";
        public int Calls;

        public Task<DictionaryLookupResult> LookupAsync(string word, string lang, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Calls);
            if (word.StartsWith("zz")) return Task.FromResult(DictionaryLookupResult.NotFound);
            return Task.FromResult(DictionaryLookupResult.Found(new DictionaryEntry
            {
                Phonetic = $"/{word}/",
                AudioUrl = $"https://example.org/{word}.ogg",
                Meanings = new List<QFlashcardMeaning>
                {
                    new() { Pos = "noun", Definition = $"{word} as noun" },
                    new() { Pos = "verb", Definition = $"{word} as verb" }
                }
            }));
        }
    }

    private sealed class FakeTranslator : ITranslationService
    {
        public string Prefix { get; init; } = "vi:";

        public Task<string?> TranslateAsync(string text, string fromLang, string toLang, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>($"{Prefix}{text}");

        /// <summary>Bản dịch theo từ loại; null = như nguồn không phân từ loại</summary>
        public Dictionary<string, string>? ByPos { get; init; }

        public Task<IReadOnlyDictionary<string, string>?> TranslateByPosAsync(string text, string fromLang, string toLang,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, string>?>(ByPos);
    }

    private static List<WordListWord> Words(int count, string prefix = "w", params string[] pos) =>
        Enumerable.Range(0, count).Select(i => new WordListWord { Word = $"{prefix}{i:D4}", Pos = pos.ToList() }).ToList();

    private static WordListImportFile File(params WordListLevel[] levels) => new()
    {
        FolderPath = new List<string> { "TOEIC", "Oxford 3000-5000" },
        SourceUrl = "https://example.org/list",
        SourceTitle = "Oxford 3000/5000",
        Levels = levels.ToList()
    };

    private static async Task<WordListImportReport> Run(Guid userId, WordListImportFile file, FakeDictionary? dictionary = null,
        FakeTranslator? translator = null, bool refresh = false)
    {
        using IServiceScope scope = CreateScope();
        IApplicationDbContext db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        WordListImporter importer = new(db, dictionary ?? new FakeDictionary(), translator ?? new FakeTranslator());
        return await importer.RunAsync(userId, file, null, CancellationToken.None, refresh);
    }

    [Test]
    public void SplitEvenly_UsesFewestEqualParts()
    {
        WordListImporter.SplitEvenly(Words(1429), 500).Select(p => p.Count).Should().Equal(477, 476, 476);
        WordListImporter.SplitEvenly(Words(500), 500).Select(p => p.Count).Should().Equal(500);
        WordListImporter.SplitEvenly(Words(0), 500).Should().BeEmpty();
    }

    [Test]
    public void SplitEvenly_MergesDuplicateWordsAndPos()
    {
        List<WordListWord> words = new()
        {
            new() { Word = "light", Pos = new() { "noun" } },
            new() { Word = "Light ", Pos = new() { "verb" } },
            new() { Word = "able", Pos = new() { "adjective" } }
        };
        List<WordListWord> part = WordListImporter.SplitEvenly(words, 500).Single();
        part.Select(w => w.Word).Should().Equal("able", "light");
        part[1].Pos.Should().Equal("noun", "verb");
    }

    [Test]
    public void PreferListedPos_PutsFormOfAfterOwnMeaning_WithinListedPos()
    {
        List<QFlashcardMeaning> run = new()
        {
            new() { Pos = "verb", Definition = "past participle of rin" },
            new() { Pos = "verb", Definition = "To move forward quickly upon two feet." },
            new() { Pos = "noun", Definition = "Act or instance of running." }
        };
        WordListImporter.PreferListedPos(run, new() { "verb", "noun" }).Select(m => m.Definition).Should().Equal(
            "To move forward quickly upon two feet.", "Act or instance of running.", "past participle of rin");

        List<QFlashcardMeaning> could = new()
        {
            new() { Pos = "verb", Definition = "simple past of can" },
            new() { Pos = "noun", Definition = "Something that could happen." }
        };
        WordListImporter.PreferListedPos(could, new() { "modal verb" }).Select(m => m.Definition).Should().Equal(
            "simple past of can", "Something that could happen.");
    }

    [Test]
    public void PreferListedPos_MovesListedPosFirst()
    {
        List<QFlashcardMeaning> meanings = new() { new() { Pos = "noun", Definition = "n" }, new() { Pos = "verb", Definition = "v" } };
        WordListImporter.PreferListedPos(meanings, new() { "modal verb" }).Select(m => m.Pos).Should().Equal("verb", "noun");
        WordListImporter.PreferListedPos(meanings, new() { "exclamation" }).Select(m => m.Pos).Should().Equal("noun", "verb");
    }

    [Test]
    public async Task Run_Flat_PutsOneSetPerLevelInFolderPath_KeepingListOrder()
    {
        Guid me = await RunAsDefaultUserAsync();
        WordListImportFile file = File(
            new WordListLevel
            {
                Name = "LC Test 01",
                Words = new() { new() { Word = "wait in line" }, new() { Word = "wipe off" }, new() { Word = "Wait in line " }, new() { Word = "alpha" } }
            },
            new WordListLevel { Name = "LC Test 02", Words = new() { new() { Word = "insert" } } });
        file.FolderPath = new() { "TOEIC", "ETS", "Vocab" };
        file.Flat = true;

        WordListImportReport report = await Run(me, file);

        report.FoldersCreated.Should().Be(3);
        report.SetsCreated.Should().Be(2);
        report.CardsAdded.Should().Be(4);
        Folder vocab = (await QueryListAsync<Folder>(q => q.Where(f => f.Name == "Vocab"))).Single();
        List<FolderQuestionSet> links = await QueryListAsync<FolderQuestionSet>(q => q.Where(x => x.FolderId == vocab.Id));
        links.Should().HaveCount(2);
        QuestionSet test1 = (await QueryListAsync<QuestionSet>(q => q.Where(s => s.Name == "LC Test 01"))).Single();
        (await QueryListAsync<Question>(q => q.Where(x => x.QuestionSetId == test1.Id)))
            .OrderBy(x => x.Order).Select(x => x.QuestionText).Should().Equal("wait in line", "wipe off", "alpha");

        (await Run(me, file)).CardsAdded.Should().Be(0);
    }

    [Test]
    public async Task Run_Flat_RejectsLevelOverSetLimit()
    {
        Guid me = await RunAsDefaultUserAsync();
        WordListImportFile file = File(new WordListLevel { Name = "Big", Words = Words(WordListImporter.MaxCardsPerSet + 1) });
        file.Flat = true;

        Func<Task> act = () => Run(me, file);

        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Test]
    public async Task Run_BuildsTreeSplitSetsAndCards()
    {
        Guid me = await RunAsDefaultUserAsync();
        WordListImportFile file = File(
            new WordListLevel { Name = "A1", Words = Words(501, "w", "verb") },
            new WordListLevel { Name = "A2", Words = Words(3, "zz", "adverb") });

        WordListImportReport report = await Run(me, file);

        report.FoldersCreated.Should().Be(4);
        report.SetsCreated.Should().Be(3);
        report.CardsAdded.Should().Be(504);
        report.LookupNotFound.Should().Be(3);

        List<Folder> folders = await QueryListAsync<Folder>(q => q.Where(f => !f.IsDeleted));
        Folder root = folders.Single(f => f.Name == "TOEIC");
        root.ParentId.Should().BeNull();
        Folder oxford = folders.Single(f => f.Name == "Oxford 3000-5000");
        oxford.ParentId.Should().Be(root.Id);
        folders.Single(f => f.Name == "A1").ParentId.Should().Be(oxford.Id);
        (await QueryListAsync<FolderUser>(q => q.Where(fu => fu.UserId == me && fu.ShareMode == FolderShareMode.Owner)))
            .Select(fu => fu.FolderId).Should().Equal(root.Id);
        (await QueryListAsync<FolderClosure>(q => q.Where(c => c.AncestorId == root.Id))).Should().HaveCount(4);

        List<QuestionSet> sets = await QueryListAsync<QuestionSet>(q => q.Where(s => !s.IsDeleted));
        sets.Select(s => s.Name).Should().BeEquivalentTo("A1 · Phần 1", "A1 · Phần 2", "A2");
        sets.Should().OnlyContain(s => s.VisibilityMode == QuestionSetVisibilityMode.Private && s.Kind == QuestionSetKind.Quiz);
        sets.Single(s => s.Name == "A1 · Phần 1").QuestionCount.Should().Be(251);
        sets.Single(s => s.Name == "A1 · Phần 1").CreatedBy.Should().Be(me);

        List<Question> questions = await QueryListAsync<Question>(q => q.Where(x => !x.IsDeleted));
        questions.Should().OnlyContain(x => x.Type == QuestionType.LanguageFlashcard);
        QTypeLanguageFlashcard found = JsonSerializer.Deserialize<QTypeLanguageFlashcard>(questions.Single(x => x.QuestionText == "w0000").DataJson!)!;
        found.Back.Phonetic.Should().Be("/w0000/");
        found.Back.AudioUrl.Should().Be("https://example.org/w0000.ogg");
        found.Back.Meanings.Select(m => m.Pos).Should().Equal("verb", "noun");
        found.Back.Meanings[0].Translation.Should().Be("vi:w0000");
        found.Lang!.To.Should().Be("vi");
        found.Source!.Url.Should().Be("https://example.org/list");
        found.Lookup!.Status.Should().Be("found");

        QTypeLanguageFlashcard missing = JsonSerializer.Deserialize<QTypeLanguageFlashcard>(questions.Single(x => x.QuestionText == "zz0000").DataJson!)!;
        missing.Back.Meanings.Should().ContainSingle();
        missing.Back.Meanings[0].Pos.Should().Be("adv");
        missing.Back.Meanings[0].Translation.Should().Be("vi:zz0000");
        missing.Lookup!.Status.Should().Be("not_found");
    }

    [Test]
    public async Task Run_Twice_IsIdempotent()
    {
        Guid me = await RunAsDefaultUserAsync();
        WordListImportFile file = File(new WordListLevel { Name = "B1", Words = Words(10) });
        await Run(me, file);

        FakeDictionary second = new();
        WordListImportReport report = await Run(me, file, second);

        report.FoldersCreated.Should().Be(0);
        report.SetsCreated.Should().Be(0);
        report.CardsAdded.Should().Be(0);
        report.CardsSkipped.Should().Be(10);
        second.Calls.Should().Be(0);
        (await CountAsync<Question>()).Should().Be(10);
        (await CountAsync<Folder>()).Should().Be(3);
    }

    [Test]
    public async Task Run_TranslationByPos_GoesToMeaningOfSamePos()
    {
        Guid me = await RunAsDefaultUserAsync();
        // danh sách gốc ghi "verb" nên nghĩa động từ đứng đầu; bản dịch chỉ có cho danh từ
        WordListImportFile file = File(new WordListLevel { Name = "A2", Words = Words(1, "w", "verb") });

        await Run(me, file, translator: new FakeTranslator { ByPos = new() { ["noun"] = "danh" } });

        Question card = (await QueryListAsync<Question>(q => q)).Single();
        QTypeLanguageFlashcard data = JsonSerializer.Deserialize<QTypeLanguageFlashcard>(card.DataJson!)!;
        data.Back.Meanings.Select(m => (m.Pos, m.Translation)).Should().Equal(("verb", null), ("noun", "danh"));
    }

    [Test]
    public async Task Run_Refresh_RebuildsUntouchedCards_KeepsEditedOnesAndIds()
    {
        Guid me = await RunAsDefaultUserAsync();
        WordListImportFile file = File(new WordListLevel { Name = "B1", Words = Words(3) });
        await Run(me, file);

        List<Question> before = await QueryListAsync<Question>(q => q);
        Question edited = before.Single(q => q.QuestionText == "w0001");
        edited.DataJson = edited.DataJson!.Replace("vi:w0001", "tự sửa");
        await UpdateAsync(edited);

        WordListImportReport report = await Run(me, file, translator: new FakeTranslator { Prefix = "new:" }, refresh: true);

        report.CardsAdded.Should().Be(0);
        report.CardsRefreshed.Should().Be(2);
        List<Question> after = await QueryListAsync<Question>(q => q);
        after.Select(q => q.Id).Should().BeEquivalentTo(before.Select(q => q.Id));
        after.Single(q => q.QuestionText == "w0000").DataJson.Should().Contain("new:w0000");
        after.Single(q => q.QuestionText == "w0002").DataJson.Should().Contain("new:w0002");
        after.Single(q => q.QuestionText == "w0001").DataJson.Should().Contain("tự sửa").And.NotContain("new:");

        // Thẻ vừa làm mới có Version 2 (như đã sửa) nên lần sau không đụng nữa
        (await Run(me, file, translator: new FakeTranslator { Prefix = "new:" }, refresh: true)).CardsRefreshed.Should().Be(0);
    }
}
