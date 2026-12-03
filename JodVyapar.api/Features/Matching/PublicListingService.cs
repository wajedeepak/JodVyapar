using JodVyapar.Api.Common.Activity;
using JodVyapar.Api.Features.Catalog;
using Microsoft.EntityFrameworkCore;

namespace JodVyapar.Api.Features.Matching;

/// <summary>The product page opened from search results, and the MatchOpened event. Only public products (see CandidateQueries).</summary>
public sealed class PublicListingService(CandidateQueries candidates, IActivityLogger activityLogger)
{
    /// <summary>
    /// An Active product with a visible seller, or null. The seller is anonymous; IsOwn tells the viewer it's theirs
    /// (always false for a visitor, <paramref name="viewerId"/> null).
    /// </summary>
    public async Task<ProductDetailDto?> GetProductAsync(Guid? viewerId, Guid productId, CancellationToken cancellationToken)
    {
        var product = candidates.PublicProducts().Where(p => p.Id == productId);
        var sellerId = await product.Select(p => (Guid?)p.SellerUserId).FirstOrDefaultAsync(cancellationToken);
        if (sellerId is null)
        {
            return null;
        }

        var dto = await product.Select(ProductService.ToPublicDto).FirstAsync(cancellationToken);
        var sellers = await candidates.LoadSellersAsync([sellerId.Value], cancellationToken);
        return sellers.TryGetValue(sellerId.Value, out var seller) ? new ProductDetailDto(dto, seller, viewerId is not null && sellerId == viewerId) : null;
    }

    /// <summary>Logs MatchOpened when the product is public. False (nothing logged) otherwise.</summary>
    public async Task<bool> LogMatchOpenedAsync(Guid userId, MatchOpenedRequest request, CancellationToken cancellationToken)
    {
        if (!await candidates.PublicProducts().AnyAsync(p => p.Id == request.ProductId, cancellationToken))
        {
            return false;
        }

        await activityLogger.LogAsync(
            ActivityEventTypes.MatchOpened,
            userId,
            ActivityTargetTypes.Product,
            request.ProductId,
            cancellationToken,
            new { score = request.Score });
        return true;
    }
}
