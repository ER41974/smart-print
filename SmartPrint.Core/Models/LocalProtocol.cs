using System.Security.Principal;
using System.Text.Json;

namespace SmartPrint.Core.Models;

public sealed record LocalCommand(string Operation, PrintRequest? Request = null, string? RequestId = null, string? Query = null);
public sealed record LocalReply(bool Success, object? Result = null, string? Error = null);
public static class LocalProtocol
{
    public static string PipeName => "SmartPrint-v1-" + WindowsIdentity.GetCurrent().User!.Value;
    public static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
}
