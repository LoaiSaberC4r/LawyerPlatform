using BuildingBlock.Domain.Results;
using BuildingBlock.Domain.SharedDto;
using LawyerPlatform.Application.Features.AdminLawyers.GetDocumentVerificationHistory;

namespace LawyerPlatform.Application.Abstractions.Lawyers;

public interface ILawyerDocumentVerificationHistoryReader
{
    Task<Result<PagedResult<LawyerDocumentVerificationHistoryItem>>> ReadAsync(
        Guid lawyerId, Guid? documentId, int pageNumber, int pageSize, CancellationToken cancellationToken);
}
