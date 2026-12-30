using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kanakkupilla.Infrastructure.Services;

internal static partial class CategoryPresentationAliasSerializer
{
    public static string Serialize(IReadOnlyList<string> aliases)
        => JsonSerializer.Serialize(
            aliases.ToArray(),
            CategoryPresentationJsonContext.Default.StringArray);

    public static IReadOnlyList<string> Deserialize(string json)
    {
        try
        {
            var aliases = JsonSerializer.Deserialize(
                json,
                CategoryPresentationJsonContext.Default.StringArray);
            if (aliases is null || aliases.Any(alias => alias is null))
                throw new JsonException("Category aliases must be a JSON array of strings.");
            return aliases;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Stored category aliases are not valid JSON string values.", ex);
        }
    }

    [JsonSerializable(typeof(string[]))]
    private partial class CategoryPresentationJsonContext : JsonSerializerContext;
}
