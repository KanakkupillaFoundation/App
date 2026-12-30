// SPDX-License-Identifier: MPL-2.0 AND MIT
// Canonical catalog SHA-256: 2fc33e1bb937eb8c508bc997663a45db43868046ed0904b979e503d2bbdcd16e
// Shared Design ENGINE SHA-256: 8a989837d64560077a8d157a61550cd0b56ba7e1df153b6a59af17a0562924c0
// Host-data licence source SHA-256: 7f1e898a923641774eb70e66a8ef5d59105c2403f603e8855b11093ea0a2183b
// Generated boilerplate: MPL-2.0; declared host mapping data: MIT.
// Retain the original host overlay licence sidecar, notices and provenance.
// Generated host resource keys; host source SHA-256 61f23f99d8adc6c67a55e7f3b47ad24fc5cd97a5b9372196d4fef69a2e40ded6.
#nullable enable

namespace Kanakkupilla.UI.Controls;

internal static class CategoryIconMap
{
    internal static global::System.Collections.Generic.IReadOnlyDictionary<string, string> Data { get; }
        = new global::System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(
            new global::System.Collections.Generic.Dictionary<string, string>(global::System.StringComparer.Ordinal)
    {
        ["IconHome"] = "home-filled",
        ["IconTransactions"] = "swap-horiz-filled",
        ["IconBudgeting"] = "calculate-filled",
        ["IconSaving"] = "savings-filled",
        ["IconSip"] = "trending-up-filled",
        ["IconTaxSaving"] = "receipt-long-filled",
        ["IconEmergencyFund"] = "verified-user-filled",
        ["IconCreditScore"] = "speed-filled",
        ["IconInsurance"] = "umbrella-filled",
        ["IconUpiSafety"] = "lock-filled",
        ["IconRetirement"] = "beach-access-filled",
        ["IconGold"] = "diamond-filled",
        ["IconDebt"] = "balance-filled",
        ["IconRealEstate"] = "home-filled",
        ["IconEpfPpf"] = "account-balance-filled",
        ["IconNps"] = "assignment-filled",
        ["IconFdRd"] = "savings-filled",
        ["IconStockMarket"] = "show-chart-filled",
        ["IconGst"] = "description-filled",
        ["IconFamilyFinance"] = "group-filled",
        ["IconDigitalBanking"] = "smartphone-filled",
        ["IconFinancialLiteracy"] = "menu-book-filled",
        ["IconFood"] = "restaurant-filled",
        ["IconGroceries"] = "shopping-cart-filled",
        ["IconRent"] = "key-filled",
        ["IconTransport"] = "directions-bus-filled",
        ["IconFuel"] = "local-gas-station-filled",
        ["IconUtilities"] = "flash-on-filled",
        ["IconMobile"] = "phone-android-filled",
        ["IconShopping"] = "shopping-bag-filled",
        ["IconEntertainment"] = "movie-filled",
        ["IconHealth"] = "local-hospital-filled",
        ["IconEducation"] = "school-filled",
        ["IconTravel"] = "flight-filled",
        ["IconEmi"] = "credit-card-filled",
        ["IconHousehold"] = "weekend-filled",
        ["IconPersonalCare"] = "spa-filled",
        ["IconSubscriptions"] = "autorenew-filled",
        ["IconSalary"] = "account-balance-wallet-filled",
        ["IconFreelance"] = "work-filled",
        ["IconInterest"] = "percent-filled",
        ["IconDividend"] = "insert-chart-filled",
        ["IconRentalIncome"] = "house-filled",
        ["IconCashback"] = "card-giftcard-filled",
        ["IconRefund"] = "reply-filled",
        ["IconOtherIncome"] = "add-circle-filled",
        ["IconGifts"] = "card-giftcard-filled",
        ["IconOther"] = "more-horiz-filled",
        ["IconGeneral"] = "category-filled",
    });

    internal static bool TryGet(string? resourceKey,
        [global::System.Diagnostics.CodeAnalysis.NotNullWhenAttribute(true)] out string? canonicalId)
    {
        canonicalId = null;
        return resourceKey is not null && Data.TryGetValue(resourceKey, out canonicalId);
    }
}
