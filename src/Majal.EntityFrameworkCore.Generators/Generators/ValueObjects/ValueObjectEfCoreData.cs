using Majal.Common.Abstractions;

namespace Majal.Generators.ValueObjects;

public readonly record struct ValueObjectEfCoreData(TypeShape Shape, string GenericType, int? MaxLength, bool IsLocal = true);
