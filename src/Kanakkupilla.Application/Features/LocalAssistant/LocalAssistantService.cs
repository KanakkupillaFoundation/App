using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;

namespace Kanakkupilla.Application.Services;

public sealed class LocalAssistantService : ILocalAssistantService
{
    private readonly IPhaseOnePlanService _plan;

    public LocalAssistantService(IPhaseOnePlanService plan)
    {
        _plan = plan;
    }

    public async Task<LocalAssistantResultDto> HandleAsync(
        string input,
        bool confirmed = false,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(input))
            return new LocalAssistantResultDto("Tell me what you want to do locally.", null, false, false, false);

        var text = input.Trim().ToLowerInvariant();
        if (text.Contains("top-up", StringComparison.Ordinal) || text.Contains("topup", StringComparison.Ordinal))
        {
            var rows = await _plan.GetAccountFundingAsync(null, ct);
            if (rows.Any(row => !row.IsCurrencyComplete))
            {
                var missingRates = rows.SelectMany(row => row.MissingExchangeRates ?? [])
                    .Distinct().OrderBy(currency => currency);
                return new LocalAssistantResultDto(
                    $"Account funding is unavailable until manual exchange rates to INR are recorded for {string.Join(", ", missingRates)}.",
                    FeatureIds.AccountFunding, false, false, false);
            }
            var required = rows.Where(r => r.RequiredTopUpInInr > 0m)
                .OrderByDescending(r => r.RequiredTopUpInInr)
                .FirstOrDefault();

            var message = required is null
                ? "Scheduled inflow covers scheduled outflow for the whole selected month. Planned top-up is zero before considering current or opening balances."
                : $"{required.AccountName} has a planned top-up of about INR {required.RequiredTopUpInInr:N0} for the whole selected-month schedule, after scheduled inflow. Current and opening balances are excluded.";
            return new LocalAssistantResultDto(message, FeatureIds.AccountFunding, false, false, false);
        }

        if (text.StartsWith("add ", StringComparison.Ordinal))
        {
            var feature = FeatureIds.MatchFeature(text[4..]) ?? FeatureIds.More;
            return new LocalAssistantResultDto(
                $"I can help add that locally. Please confirm, then I will open {FeatureIds.ToDisplayName(feature)} so you can review before saving.",
                feature,
                !confirmed,
                true,
                confirmed);
        }

        var target = FeatureIds.MatchFeature(text);
        if (target is not null)
            return new LocalAssistantResultDto($"Opening {FeatureIds.ToDisplayName(target)}.", target, false, false, false);

        return new LocalAssistantResultDto(
            "I can open features, answer account top-up questions, and guide local add flows. No cloud AI is used.",
            FeatureIds.More,
            false,
            false,
            false);
    }
}
