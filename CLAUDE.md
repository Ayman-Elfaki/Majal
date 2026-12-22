# Majal

Typed-state aggregates and self-contained feature slices for .NET 11 and C# 15, written as an attribute DSL and completed
by source generators. This is the 4.0 redesign; 2.x is on `main`, and nothing carries over from it. `docs/`, `Readme.md`
and `samples/EShop.Web` still describe 2.x until the redesign is finished.

## Commands

```bash
dotnet build Majal.slnx -warnaserror
dotnet test tests/Majal.Tests              # generators, snapshots, programs that must not compile
dotnet test tests/Majal.FunctionalTests    # the sample over HTTP, on SQLite and PostgreSQL (needs Docker)
```

Accept an intended change of generated code with `MAJAL_UPDATE_SNAPSHOTS=1 dotnet test tests/Majal.Tests`.

## Layout

- `src/Majal.Abstractions`: attributes, `Decision<T>`, value types, ports. The BCL only.
- `src/Majal`: the slice pipeline, `FieldReader`, modules and hosting. Its package carries the generators.
- `src/Majal.SourceGeneration.Common/Model`: what generators read from the source. `src/Majal.Generators`: what they write.
- `src/Majal.Generators/Analyzers`: checks on declarations and on usage. `src/Majal.CodeFixes`: quick fixes, apart because the
  compiler loads analyzers without the editor libraries.
- `src/Majal.EntityFrameworkCore`, `src/Majal.AspNetCore`: integrations, each an `IModuleVisitor` over the modules.
- `samples/EShop`: the sample, which the functional tests run.

## Design rules

- **Illegal states do not compile.** Every state is a type; `Start`, `Become` and `Stay` are the only ways to a new one.
  A new guarantee gets a case in `IllegalProgramTests`.
- **The markers can be trusted.** A decision method others can call must be `[Factory]` or `[Transition]` (MJ107, MJ108).
- **EF Core never sees an aggregate.** It tracks the generated row, `EfRepository` copies snapshots onto it, and only
  generated code writes rows, through `UnsafeAccessor`.
- **Who reports what.** The generator reports only what keeps it from generating: the compiler skips analyzers once a
  declaration is wrong, and a missing generated type makes it wrong. Every other check is in an analyzer, where it can be
  suppressed and fixed. A new check needs a row in `AnalyzerReleases.Unshipped.md`, a rejected program, and a near miss
  when it could raise a false alarm.
- **Business refusals are values** (`Refused` with a stable code); exceptions are for bugs and corrupt data.
- **Generated code is thin.** Behavior belongs in the runtime, where it can be read and debugged.
- **Generators cannot see each other's output**, so each reads the user's source through the shared model. Models are
  equatable records of strings and other models, never symbols.
- Loading does not run value object rules again: rules tighten over time, and old rows must still load.
- Package versions are in `Directory.Packages.props` only. Generators target Roslyn 5.9 and `netstandard2.0`.
