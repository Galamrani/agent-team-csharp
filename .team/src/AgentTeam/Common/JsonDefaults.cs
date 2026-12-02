using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AgentTeam.Common;

/// <summary>One JSON style for every file the team reads and writes (tasks.json, plan.json).</summary>
public static class JsonDefaults
{
    static readonly JsonNamingPolicy Naming = JsonNamingPolicy.SnakeCaseLower;   // DependsOn <-> depends_on, PrOpen <-> pr_open

    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = Naming,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,   // keep quotes and non-ASCII readable in the files
        Converters = { new JsonStringEnumConverter(Naming, allowIntegerValues: false) },
    };

    /// <summary>How an enum value is written in the JSON files ("pr_open"), for display.</summary>
    public static string NameOf<TEnum>(TEnum value) where TEnum : struct, Enum => Naming.ConvertName(value.ToString());
}
