using JodVyapar.Api.Common.Activity;
using JodVyapar.Api.Features.Catalog;
using JodVyapar.Api.Features.Requirements;
using Microsoft.EntityFrameworkCore;

namespace JodVyapar.Api.Features.Matching;

/// <summary>Read-only listing pages opened from results, and the MatchOpened event. Only public listings (see CandidateQueries).</summary>
public sealed class PublicListingService(CandidateQueries candidates, IActivityLogger activityLogger)
{
    /// <summary>An Active product with a visible seller, or null.</summary>
    public async Task<ProductDetailDto?> GetProductAsync(Guid productId, CancellationToken cancellationToken)
    {
        var product = candidates.PublicProducts().Where(p => p.Id == productId);
        var sellerId = await product.Select(p => (Guid?)p.SellerUserId).FirstOrDefaultAsync(cancellationToken);
        if (sellerId is null)
        {
            return null;
        }

        var dto = await product.Select(ProductService.ToPublicDto).FirstAsync(cancellationToken);
        var owners = await candidates.LoadOwnersAsync([sellerId.Value], cancellationToken);
        return owners.TryGetValue(sellerId.Value, out var seller) ? new ProductDetailDto(dto, seller) : null;
    }

    /// <summary>An Active, unexpired requirement with a visible buyer, or null.</summary>
    public async Task<RequirementDetailDto?> GetRequirementAsync(Guid requirementId, CancellationToken cancellationToken)
    {
        var requirement = candidates.PublicRequirements().Where(r => r.Id == requirementId);
        var buyerId = await requirement.Select(r => (Guid?)r.BuyerUserId).FirstOrDefaultAsync(cancellationToken);
        if (buyerId is null)
        {
            return null;
        }

        var dto = await requirement.Select(RequirementService.ToPublicDto).FirstAsync(cancellationToken);
        var owners = await candidates.LoadOwnersAsync([buyerId.Value], cancellationToken);
        return owners.TryGetValue(buyerId.Value, out var buyer) ? new RequirementDetailDto(dto, buyer) : null;
    }

    /// <summary>Logs MatchOpened when the target is a public listing. False (nothing logged) otherwise.</summary>
    public async Task<bool> LogMatchOpenedAsync(Guid userId, MatchOpenedRequest request, CancellationToken cancellationToken)
    {
        var isProduct = request.TargetType == ActivityTargetTypes.Product;
        var exists = isProduct
            ? await candidates.PublicProducts().AnyAsync(p => p.Id == request.TargetId, cancellationToken)
            : await candidates.PublicRequirements().AnyAsync(r => r.Id == request.TargetId, cancellationToken);
        if (!exists)
        {
            return false;
        }

        await activityLogger.LogAsync(
            ActivityEventTypes.MatchOpened,
            userId,
            isProduct ? ActivityTargetTypes.Product : ActivityTargetTypes.Requirement,
            request.TargetId,
            cancellationToken,
            new { score = request.Score });
        return true;
    }
}
