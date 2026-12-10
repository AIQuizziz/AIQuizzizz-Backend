using CleanArchitectureBase.Application.Common.Exceptions;
using CleanArchitectureBase.Application.Common.Interfaces;
using CleanArchitectureBase.Application.Questions.Dtos;
using CleanArchitectureBase.Application.Questions.Services;
using CleanArchitectureBase.Application.QuestionSets.Services;
using CleanArchitectureBase.Domain.Constants;

namespace CleanArchitectureBase.Application.QuestionSets.Queries;

public class GetQuestionSetQuestionsQuery : IRequest<List<QuestionResponseDto>>
{
    public Guid QuestionSetId { get; set; }
}

public class GetQuestionSetQuestionsQueryHandler : IRequestHandler<GetQuestionSetQuestionsQuery, List<QuestionResponseDto>>
{

    private IQuestionSetService _questionSetService;
    private IQuestionService _questionService;
    private IUser _user;

    public GetQuestionSetQuestionsQueryHandler(IApplicationDbContext context, IQuestionSetService questionSetService, IUser user,
        IQuestionService questionService)
    {
        _questionSetService = questionSetService;
        _user = user;
        _questionService = questionService;
    }

    public async Task<List<QuestionResponseDto>> Handle(GetQuestionSetQuestionsQuery request, CancellationToken cancellationToken)
    {
        var questionSet = await _questionSetService.GetActiveQuestionSet(request.QuestionSetId, cancellationToken);
        if (questionSet == null)
            throw new ErrorCodeException(ErrorCodes.QUESTION_SET_NOT_FOUND);

        if (questionSet == null) throw new ErrorCodeException(ErrorCodes.QUESTION_SET_NOT_FOUND);
        var canView = await _questionSetService.CanUserViewQuestionSet(_user.UserId, questionSet);
        if (canView == false) throw new ErrorCodeException(ErrorCodes.COMMON_FORBIDDEN, "You are not allowed to view this question set");

        QuestionSetKindGuard.EnsureQuiz(questionSet);

        var result = await _questionService.GetQuestionsBySetIdForDetailAsync(request.QuestionSetId, _user.UserId, cancellationToken);
        return result;
    }
}
