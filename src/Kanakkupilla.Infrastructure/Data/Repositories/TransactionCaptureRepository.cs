using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Infrastructure.Services.Operations;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Data.Repositories;

public sealed class TransactionCaptureRepository : ITransactionCaptureRepository
{
    private readonly KanakkupillaDbContext _context;

    private readonly DatabaseRequestConnection? _request;

    public TransactionCaptureRepository(KanakkupillaDbContext context, DatabaseRequestConnection? request = null)
    {
        _context = context;
        _request = request;
    }

    public Task<TransactionCaptureDefault?> GetDefaultAsync(
        Guid userId,
        TransactionType transactionType,
        CancellationToken ct = default)
        => _context.TransactionCaptureDefaults
            .AsNoTracking()
            .Include(item => item.Account)
            .Include(item => item.TransferToAccount)
            .SingleOrDefaultAsync(
                item => item.UserId == userId && item.TransactionType == transactionType,
                ct);

    public async Task<IReadOnlyList<TransactionCaptureTemplate>> GetTemplatesAsync(
        Guid userId,
        CancellationToken ct = default)
        => await _context.TransactionCaptureTemplates
            .AsNoTracking()
            .Include(item => item.Account)
            .Include(item => item.TransferToAccount)
            .Where(item => item.UserId == userId)
            .OrderBy(item => item.Name)
            .ThenBy(item => item.Id)
            .ToListAsync(ct);

    public Task<bool> TemplateNameExistsAsync(
        Guid userId,
        string normalizedName,
        CancellationToken ct = default)
    {
        var foldedName = normalizedName.ToLowerInvariant();
        return _context.TransactionCaptureTemplates.AsNoTracking().AnyAsync(
            item => item.UserId == userId && item.Name.ToLower() == foldedName,
            ct);
    }

    public async Task UpsertDefaultAsync(
        TransactionCaptureDefault captureDefault,
        CancellationToken ct = default)
    {
        var existing = await _context.TransactionCaptureDefaults.FindAsync(
            [captureDefault.UserId, captureDefault.TransactionType],
            ct);
        if (existing is null)
        {
            await _context.TransactionCaptureDefaults.AddAsync(captureDefault, ct);
        }
        else
        {
            existing.AccountId = captureDefault.AccountId;
            existing.Category = captureDefault.Category;
            existing.TransferToAccountId = captureDefault.TransferToAccountId;
            existing.UpdatedAtUtc = captureDefault.UpdatedAtUtc;
        }

        _request?.RevalidateAtEffect();
        await _context.SaveChangesAsync(ct);
    }

    public async Task AddTemplateAsync(
        TransactionCaptureTemplate template,
        CancellationToken ct = default)
    {
        template.Account = null!;
        template.TransferToAccount = null;
        await _context.TransactionCaptureTemplates.AddAsync(template, ct);
        try
        {
            _request?.RevalidateAtEffect();
            await _context.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception)
        {
            _context.Entry(template).State = EntityState.Detached;
            throw new InvalidOperationException(
                "A fast-capture template already uses that name or its accounts changed.",
                exception);
        }
    }

    public async Task DeleteTemplateAsync(
        Guid userId,
        Guid templateId,
        CancellationToken ct = default)
    {
        var template = await _context.TransactionCaptureTemplates.SingleOrDefaultAsync(
            item => item.UserId == userId && item.Id == templateId,
            ct);
        if (template is null)
            return;

        _context.TransactionCaptureTemplates.Remove(template);
        _request?.RevalidateAtEffect();
        await _context.SaveChangesAsync(ct);
    }

    public async Task ClearAsync(Guid userId, CancellationToken ct = default)
    {
        var defaults = await _context.TransactionCaptureDefaults
            .Where(item => item.UserId == userId)
            .ToListAsync(ct);
        var templates = await _context.TransactionCaptureTemplates
            .Where(item => item.UserId == userId)
            .ToListAsync(ct);
        _context.TransactionCaptureDefaults.RemoveRange(defaults);
        _context.TransactionCaptureTemplates.RemoveRange(templates);
        _request?.RevalidateAtEffect();
        await _context.SaveChangesAsync(ct);
    }
}
