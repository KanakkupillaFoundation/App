using System.Security.Cryptography;
using Kanakkupilla.Application.Interfaces;

namespace Kanakkupilla.Infrastructure.Services;

/// <summary>Retains one bounded preview without retaining any scoped database state.</summary>
public sealed class StatementImportPreviewStore : IStatementImportPreviewLifetime
{
    private readonly object _sync = new();
    private long _generation;
    private Guid _previewId;
    private StoredPreview? _preview;

    internal long Generation
    {
        get { lock (_sync) return _generation; }
    }

    internal bool IsCurrentGeneration(long generation)
    {
        lock (_sync) return _generation == generation;
    }

    internal void Store(Guid previewId, Guid ownerId, long generation,
        StatementImportService.PreviewState state)
    {
        lock (_sync)
        {
            if (generation != _generation)
                throw new InvalidOperationException("The statement preview expired. Preview the file again before importing.");
            ClearCurrent();
            _previewId = previewId;
            _preview = new StoredPreview(ownerId, generation, state);
        }
    }

    internal StoredPreview? Take(Guid previewId, Guid ownerId)
    {
        lock (_sync)
        {
            if (_previewId != previewId || _preview is null)
                return null;
            var preview = _preview;
            if (preview.OwnerId != ownerId || preview.Generation != _generation)
            {
                ClearCurrent();
                return null;
            }
            _preview = null;
            _previewId = Guid.Empty;
            return preview;
        }
    }

    public void Invalidate(Guid? previewId = null)
    {
        lock (_sync)
        {
            if (previewId.HasValue && previewId.Value != _previewId)
                return;
            _generation++;
            ClearCurrent();
        }
    }

    private void ClearCurrent()
    {
        if (_preview is not null)
            CryptographicOperations.ZeroMemory(_preview.State.Bytes);
        _preview = null;
        _previewId = Guid.Empty;
    }

    internal sealed record StoredPreview(
        Guid OwnerId, long Generation, StatementImportService.PreviewState State);
}
