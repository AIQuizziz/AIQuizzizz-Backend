using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Models;
using CleanArchitectureBase.Application.EssaySets.Commands;
using CleanArchitectureBase.Application.EssaySets.Dtos;
using CleanArchitectureBase.Application.EssaySets.Queries;
using CleanArchitectureBase.Domain.Constants;
using CleanArchitectureBase.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using static CleanArchitectureBase.Application.Command.UnitTests.Testing;

namespace CleanArchitectureBase.Application.Command.UnitTests.EssaySets;

public class EssaySetCrudTests : BaseTestFixture
{
    private static Task<Guid> CreateSetAsync(string name = "Phỏng vấn .NET",
        QuestionSetVisibilityMode mode = QuestionSetVisibilityMode.Private) =>
        SendAsync(new CreateEssaySetCommand { Name = name, Description = "desc", VisibilityMode = mode });

    [Test]
    public async Task Create_CreatesEssayKindOwnedByUser()
    {
        Guid userId = await RunAsDefaultUserAsync();

        Guid id = await CreateSetAsync();

        QuestionSet? set = await FindAsync<QuestionSet>(id);
        set!.Kind.Should().Be(QuestionSetKind.Essay);
        set.QuestionCount.Should().Be(0);
        QuestionSetUser? owner = await FindAsync<QuestionSetUser>(userId, id);
        owner!.ShareMode.Should().Be(QuestionSetUserShareMode.Owner);
    }

    [Test]
    public async Task Create_RejectsEmptyName()
    {
        await RunAsDefaultUserAsync();

        await FluentActions.Invoking(() => CreateSetAsync("  ")).Should().ThrowAsync<ErrorCodeException>();
    }

    [Test]
    public async Task Update_ByNonEditor_Forbidden()
    {
        await RunAsDefaultUserAsync();
        Guid id = await CreateSetAsync(mode: QuestionSetVisibilityMode.Public);
        await RunAsDefaultUserAsync(1);

        ErrorCodeException ex = (await FluentActions.Invoking(() => SendAsync(new UpdateEssaySetCommand
            {
                EssaySetId = id, Name = "x", VisibilityMode = QuestionSetVisibilityMode.Public
            }))
            .Should().ThrowAsync<ErrorCodeException>()).Which;
        ex.Errors.Should().ContainKey(ErrorCodes.COMMON_FORBIDDEN);
    }

    [Test]
    public async Task Update_ChangesNameAndVisibility()
    {
        await RunAsDefaultUserAsync();
        Guid id = await CreateSetAsync();

        await SendAsync(new UpdateEssaySetCommand
        {
            EssaySetId = id, Name = "Mới", Description = null, VisibilityMode = QuestionSetVisibilityMode.Public
        });

        QuestionSet? set = await FindAsync<QuestionSet>(id);
        set!.Name.Should().Be("Mới");
        set.VisibilityMode.Should().Be(QuestionSetVisibilityMode.Public);
    }

    [Test]
    public async Task Update_WithoutVisibility_IsRejected_SetStaysPrivate()
    {
        await RunAsDefaultUserAsync();
        Guid id = await CreateSetAsync();

        await FluentActions.Invoking(() => SendAsync(new UpdateEssaySetCommand { EssaySetId = id, Name = "Mới" }))
            .Should().ThrowAsync<Exception>();

        (await FindAsync<QuestionSet>(id))!.VisibilityMode.Should().Be(QuestionSetVisibilityMode.Private);
    }

    [Test]
    public async Task Delete_SoftDeletes()
    {
        await RunAsDefaultUserAsync();
        Guid id = await CreateSetAsync();

        await SendAsync(new DeleteEssaySetCommand { EssaySetId = id });

        List<QuestionSet> sets = await QueryListAsync<QuestionSet>(q => q.IgnoreQueryFilters().Where(s => s.Id == id));
        sets.Single().IsDeleted.Should().BeTrue();
    }

    [Test]
    public async Task SearchPublic_ReturnsOnlyEssayPublicSets()
    {
        await RunAsDefaultUserAsync(1);
        Guid otherPrivate = await CreateSetAsync("private");
        await RunAsDefaultUserAsync();
        Guid essayPublic = await CreateSetAsync("public essay", QuestionSetVisibilityMode.Public);
        Guid quizPublic = Guid.NewGuid();
        await AddAsync(new QuestionSet { Id = quizPublic, Name = "quiz", VisibilityMode = QuestionSetVisibilityMode.Public });

        PaginatedList<EssaySetListItemDto> result = await SendAsync(new SearchEssaySetsQuery { Scope = EssaySetScope.Public });

        result.Items.Select(i => i.Id).Should().Equal(essayPublic);
        result.Items.Select(i => i.Id).Should().NotContain(new[] { otherPrivate, quizPublic });
    }

    [Test]
    public async Task SearchMine_IncludesSharedSets()
    {
        Guid me = await RunAsDefaultUserAsync();
        Guid mine = await CreateSetAsync("mine");
        await RunAsDefaultUserAsync(1);
        Guid shared = await CreateSetAsync("shared");
        Guid notShared = await CreateSetAsync("not shared");
        await AddAsync(new QuestionSetUser { UserId = me, QuestionSetId = shared, ShareMode = QuestionSetUserShareMode.ViewOnly });
        await RunAsDefaultUserAsync();

        PaginatedList<EssaySetListItemDto> result = await SendAsync(new SearchEssaySetsQuery { Scope = EssaySetScope.Mine });

        result.Items.Select(i => i.Id).Should().BeEquivalentTo(new[] { mine, shared });
        result.Items.Select(i => i.Id).Should().NotContain(notShared);
    }

    [Test]
    public async Task Search_FiltersByKeyword()
    {
        await RunAsDefaultUserAsync();
        Guid java = await CreateSetAsync("Java core", QuestionSetVisibilityMode.Public);
        await CreateSetAsync("Python", QuestionSetVisibilityMode.Public);

        PaginatedList<EssaySetListItemDto> result = await SendAsync(new SearchEssaySetsQuery
        {
            Scope = EssaySetScope.Public, Keyword = "java"
        });

        result.Items.Select(i => i.Id).Should().Equal(java);
    }

    [Test]
    public async Task Detail_ReturnsPermissionsAndQuestions()
    {
        await RunAsDefaultUserAsync();
        Guid id = await CreateSetAsync();

        EssaySetDetailDto detail = await SendAsync(new GetEssaySetDetailQuery { EssaySetId = id });

        detail.Id.Should().Be(id);
        detail.CanEdit.Should().BeTrue();
        detail.CanDelete.Should().BeTrue();
        detail.Questions.Should().BeEmpty();
        detail.Media.Should().BeEmpty();
    }

    [Test]
    public async Task Detail_OnQuizSet_Rejected()
    {
        await RunAsDefaultUserAsync();
        Guid quiz = Guid.NewGuid();
        await AddAsync(new QuestionSet { Id = quiz, Name = "quiz", VisibilityMode = QuestionSetVisibilityMode.Public });

        ErrorCodeException ex = (await FluentActions.Invoking(() => SendAsync(new GetEssaySetDetailQuery { EssaySetId = quiz }))
            .Should().ThrowAsync<ErrorCodeException>()).Which;
        ex.Errors.Should().ContainKey(ErrorCodes.QUESTION_SET_KIND_NOT_SUPPORTED);
    }

    [Test]
    public async Task Detail_PrivateSetOfOther_Forbidden()
    {
        await RunAsDefaultUserAsync(1);
        Guid id = await CreateSetAsync();
        await RunAsDefaultUserAsync();

        ErrorCodeException ex = (await FluentActions.Invoking(() => SendAsync(new GetEssaySetDetailQuery { EssaySetId = id }))
            .Should().ThrowAsync<ErrorCodeException>()).Which;
        ex.Errors.Should().ContainKey(ErrorCodes.COMMON_FORBIDDEN);
    }
}
