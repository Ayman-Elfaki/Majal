# Getting Started with Majal

Majal is a Roslyn-based source generator library designed to simplify the implementation of Domain-Driven Design (DDD) patterns in C#. It automatically generates boilerplate code for your domain models, allowing you to focus on the business logic.

## Installation

Majal is distributed as a NuGet package. You can install it using the .NET CLI or the NuGet Package Manager.

### .NET CLI

```bash
dotnet add package Majal
```

### NuGet Package Manager

```powershell
Install-Package Majal
```

## Basic Usage

To use Majal, simply mark your classes with the appropriate attributes. The source generators will then produce the necessary partial class implementations.

### 1. Define your Domain Model

```csharp
using Majal;

namespace MyProject.Domain;

public sealed record UserRegistered(Guid UserId) : IDomainEvent;

[Aggregate, Auditable, SoftDeletable]
public sealed partial class User
{
    public string Username { get; private set; } = string.Empty;

    public static User Register(string username)
    {
        var user = new User { Username = username };
        user.Raise(new UserRegistered(user.Id));
        return user;
    }
}
```

### 2. Build your Project

Majal generates the rest of `User`:

- `Id`: a time-ordered `Guid` (UUID v7), assigned when the user is created.
- Equality by type and id (`Equals`, `GetHashCode`, `==`, `!=`).
- `Raise`, `DomainEvents`, `DequeueDomainEvents()`, `Touch()` and a `Version` concurrency token.
- `CreatedAt` and `UpdatedAt`, stamped on save.
- `DeletedAt`, `Delete(now)` and `Restore()`.

### 3. Use the Generated Code

```csharp
var user = User.Register("jdoe");
// user.Id is already set, so the UserRegistered event carries it.
```

Add `Majal.EntityFrameworkCore` and inherit from `MajalDbContext` to have the timestamps, soft deletes and versions
handled on save.

## Next Steps

Explore the detailed guides for each component:

- [Aggregates Guide](aggregates.md)
- [Entities Guide](entities.md)
- [Value Objects Guide](value-objects.md)
- [Soft Deletes Guide](soft-deletes.md)
- [Auditables Guide](auditables.md)
- [Translatables Guide](translatables.md)
- [Sortables Guide](sortables.md)
- [Scopes Guide](scopes.md)
- [State Machines Guide](state-machines.md)
- [Timelines Guide](timelines.md)
- [Domain Errors Guide](errors.md)
- [Modules Guide](modules.md) (including automatic `[Scoped]` / `[Singleton]` / `[Transient]` service registration)
- [EF Core Integration](ef-core.md)
