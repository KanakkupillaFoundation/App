using System.Text.Json.Serialization;

namespace Kanakkupilla.Platform.Desktop.Services;

[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class DesktopJsonContext : JsonSerializerContext;
