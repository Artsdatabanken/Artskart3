using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Artskart3.Core.Application.DTOs;

public sealed record StartExportResponseDto(
    [property: Required] int JobId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AnonymousToken);
