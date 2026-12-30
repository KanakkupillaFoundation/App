using Microsoft.EntityFrameworkCore;
#if !KANAKKUPILLA_GENERATE_COMPILED_MODEL
using Kanakkupilla.Infrastructure.Data.CompiledModels;
#endif

namespace Kanakkupilla.Infrastructure.Data;

/// <summary>Shares the explicit SQLite model selection for active and staged local databases.</summary>
internal static class DbContextModelConfiguration
{
    public static DbContextOptionsBuilder<KanakkupillaDbContext> UseApplicationModel(
        this DbContextOptionsBuilder<KanakkupillaDbContext> options)
    {
        UseApplicationModel((DbContextOptionsBuilder)options);
        return options;
    }

    public static DbContextOptionsBuilder UseApplicationModel(
        this DbContextOptionsBuilder options)
    {
#if KANAKKUPILLA_GENERATE_COMPILED_MODEL
        // The generation build must use canonical OnModelCreating instead of the
        // previous EF version's generated model. Shipping builds always use it.
        return options;
#else
        return options.UseModel(KanakkupillaDbContextModel.Instance);
#endif
    }
}
