using DiveHub.Application;
using DiveHub.Domain;
using Microsoft.EntityFrameworkCore;

namespace DiveHub.Infrastructure;

public sealed partial class CommerceService
{
    public async Task<IReadOnlyList<ProductReviewItem>> GetReviewsAsync(
        int? productId,
        Guid? userId,
        bool admin,
        CancellationToken ct)
    {
        var query = db.ProductReviews.AsNoTracking().AsQueryable();
        if (productId is int id) query = query.Where(x => x.ProductId == id);
        if (!admin)
        {
            query = userId is Guid customerId
                ? query.Where(x => x.CustomerUserId == customerId)
                : query.Where(x => x.Status == ProductReviewStatus.Approved);
        }
        return await query.OrderByDescending(x => x.CreatedAtUtc).Take(200)
            .Select(x => new ProductReviewItem(x.Id, x.ProductId, x.Product.Name, x.CustomerUserId,
                x.Title, x.Content, x.Status, x.CreatedAtUtc))
            .ToListAsync(ct);
    }

    public async Task<long> CreateReviewAsync(
        Guid userId,
        SaveReviewRequest request,
        CancellationToken ct)
    {
        var title = request.Title.Trim();
        var content = request.Content.Trim();
        CommerceRules.Require(title.Length is >= 2 and <= 160 && content.Length is >= 10 and <= 4000,
            "Review title or content length is invalid.");
        CommerceRules.Require(!ContainsMarkup(title) && !ContainsMarkup(content),
            "HTML is not allowed in reviews.");
        CommerceRules.Require(await db.CommerceProducts.AnyAsync(x => x.Id == request.ProductId && x.IsActive, ct),
            "Product not found.", 404);
        CommerceRules.Require(!await db.ProductReviews.AnyAsync(
            x => x.ProductId == request.ProductId && x.CustomerUserId == userId, ct),
            "You already reviewed this product.", 409);
        var review = new ProductReview
        {
            ProductId = request.ProductId,
            CustomerUserId = userId,
            Title = title,
            Content = content,
            Status = ProductReviewStatus.Pending
        };
        db.ProductReviews.Add(review);
        await db.SaveChangesAsync(ct);
        return review.Id;
    }

    public async Task ModerateReviewAsync(
        long reviewId,
        Guid adminUserId,
        ModerateReviewRequest request,
        CancellationToken ct)
    {
        CommerceRules.Require(request.Status is ProductReviewStatus.Approved or ProductReviewStatus.Rejected,
            "Choose approved or rejected.");
        var review = await db.ProductReviews.SingleOrDefaultAsync(x => x.Id == reviewId, ct);
        CommerceRules.Require(review is not null, "Review not found.", 404);
        review!.Status = request.Status;
        review.ModeratedAtUtc = DateTime.UtcNow;
        review.ModeratedByUserId = adminUserId;
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<SupportThreadItem>> GetSupportThreadsAsync(
        Guid? userId,
        CancellationToken ct)
    {
        var query = db.CustomerSupportThreads.AsNoTracking().AsSplitQuery()
            .Include(x => x.Messages).AsQueryable();
        if (userId is Guid customerId) query = query.Where(x => x.CustomerUserId == customerId);
        return await query.OrderBy(x => x.Status == CustomerSupportStatus.Resolved)
            .ThenByDescending(x => x.UpdatedAtUtc).Take(200)
            .Select(x => new SupportThreadItem(x.Id, x.CustomerUserId, x.Subject, x.Status,
                x.CreatedAtUtc, x.UpdatedAtUtc, x.Messages.OrderBy(m => m.CreatedAtUtc)
                    .Select(m => new SupportMessageItem(m.Id, m.AuthorUserId, m.IsAdminReply,
                        m.Content, m.CreatedAtUtc)).ToArray()))
            .ToListAsync(ct);
    }

    public async Task<Guid> CreateSupportThreadAsync(
        Guid userId,
        CreateSupportThreadRequest request,
        CancellationToken ct)
    {
        var subject = request.Subject.Trim();
        var message = request.Message.Trim();
        CommerceRules.Require(subject.Length is >= 3 and <= 180 && message.Length is >= 5 and <= 5000,
            "Support subject or message length is invalid.");
        CommerceRules.Require(!ContainsMarkup(subject) && !ContainsMarkup(message),
            "HTML is not allowed in support messages.");
        var thread = new CustomerSupportThread
        {
            CustomerUserId = userId,
            Subject = subject,
            Status = CustomerSupportStatus.Open
        };
        thread.Messages.Add(new CustomerSupportMessage
        {
            AuthorUserId = userId,
            Content = message,
            IsAdminReply = false
        });
        db.CustomerSupportThreads.Add(thread);
        await db.SaveChangesAsync(ct);
        return thread.Id;
    }

    public async Task AddSupportMessageAsync(
        Guid threadId,
        Guid actorUserId,
        bool isAdmin,
        AddSupportMessageRequest request,
        CancellationToken ct)
    {
        var content = request.Message.Trim();
        CommerceRules.Require(content.Length is >= 1 and <= 5000, "Support message length is invalid.");
        CommerceRules.Require(!ContainsMarkup(content), "HTML is not allowed in support messages.");
        var thread = await db.CustomerSupportThreads.SingleOrDefaultAsync(x => x.Id == threadId, ct);
        CommerceRules.Require(thread is not null && (isAdmin || thread.CustomerUserId == actorUserId),
            "Support thread not found.", 404);
        CommerceRules.Require(thread!.Status != CustomerSupportStatus.Resolved,
            "Resolved support threads cannot receive new messages.", 409);
        db.CustomerSupportMessages.Add(new CustomerSupportMessage
        {
            ThreadId = thread.Id,
            AuthorUserId = actorUserId,
            IsAdminReply = isAdmin,
            Content = content
        });
        thread.Status = isAdmin ? CustomerSupportStatus.AwaitingCustomer : CustomerSupportStatus.Open;
        thread.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        if (isAdmin)
        {
            await notifications.QueueCommerceAsync(thread.CustomerUserId,
                CustomerNotificationKind.SupportReply,
                $"support:{thread.Id}:reply:{thread.UpdatedAtUtc.Ticks}",
                "Support replied",
                $"There is a new reply to: {thread.Subject}", ct);
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task ChangeSupportStatusAsync(
        Guid threadId,
        ChangeSupportStatusRequest request,
        CancellationToken ct)
    {
        CommerceRules.Require(Enum.IsDefined(request.Status), "Invalid support status.");
        var thread = await db.CustomerSupportThreads.SingleOrDefaultAsync(x => x.Id == threadId, ct);
        CommerceRules.Require(thread is not null, "Support thread not found.", 404);
        thread!.Status = request.Status;
        thread.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    private static bool ContainsMarkup(string value) =>
        value.Contains('<') || value.Contains('>');
}
