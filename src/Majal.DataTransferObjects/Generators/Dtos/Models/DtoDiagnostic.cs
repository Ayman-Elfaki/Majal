using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;

namespace Majal.Generators.Dtos.Models;

public readonly record struct DtoDiagnostic(
    string Id,
    string Title,
    string Message,
    DiagnosticSeverity Severity,
    LocationInfo? Location = null
);
