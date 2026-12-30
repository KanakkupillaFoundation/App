namespace Kanakkupilla.Application.Interfaces;

/// <summary>Discards sensitive, unconfirmed statement data across presentation lifecycles.</summary>
public interface IStatementImportPreviewLifetime
{
    /// <summary>Invalidates all previews, or the specified preview when it is still current.</summary>
    void Invalidate(Guid? previewId = null);
}
