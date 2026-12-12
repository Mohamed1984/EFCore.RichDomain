# EFCore.RichDomain documentation

EFCore.RichDomain is a C# source generator for EF Core entity models written as rich domain models. You declare relationships as private fields. It generates the navigation properties, lazy and async loading, foreign-key properties, and the code that keeps both ends of every relationship consistent in memory.

**Design philosophy: write business logic with OOP patterns, as if every entity were in memory.** Navigate the object graph, call methods on related objects, and keep the rules inside the entities. The generator makes that assumption hold: whatever isn't loaded is loaded when reached, every change keeps the graph consistent, and nothing reaches the database until `SaveChanges`. See [Design philosophy](1-overview.md#design-philosophy-write-the-model-as-if-every-entity-were-in-memory).

## Contents

1. [Overview](1-overview.md): the design philosophy, what the generator is for, and the gap in EF Core it closes.
2. [Quick start](2-quick-start.md): install, write a model, use it.
3. [Reference](3-reference/README.md)
   - [Annotations](3-reference/annotations.md): every attribute the generator reads, and what it generates.
   - [Many-to-one and one-to-many](3-reference/many-to-one.md)
   - [Many-to-many](3-reference/many-to-many.md)
   - [One-to-one](3-reference/one-to-one.md)
   - [Inheritance: TPH, TPT, TPC](3-reference/inheritance.md)
   - [Design patterns](3-reference/design-patterns.md): the patterns the generated code implements.
   - [Diagnostics](3-reference/diagnostics.md): DDD001–DDD010.
4. [Best practices](4-best-practices.md): how to structure a business model around the generator.
5. [Limitations](5-limitations.md)
6. [Internals](6-internals.md): how the generator and the analyzer work.

## NuGet packages

| Package | Version | Purpose | Reference it from |
|---|---|---|---|
| [EFCore.RichDomain](https://www.nuget.org/packages/EFCore.RichDomain) | 1.0.16 | The source generator and the DDD006 analyzer. Compile-time only: nothing is added to your output. | The project that contains your entity classes |
| [EFCore.RichDomain.Annotations](https://www.nuget.org/packages/EFCore.RichDomain.Annotations) | 1.0.4 | The attributes: `[ModelEntity]`, `[GenerateNavigation]`, `[GenerateAddRemove]`, `[DeleteOrphans]`. A small runtime library (netstandard2.0). | The same project |

```xml
<ItemGroup>
  <PackageReference Include="EFCore.RichDomain" Version="1.0.16" PrivateAssets="all" />
  <PackageReference Include="EFCore.RichDomain.Annotations" Version="1.0.4" />
  <PackageReference Include="Microsoft.EntityFrameworkCore" Version="11.0.0" />
</ItemGroup>
```

Or with the .NET CLI:

```bash
dotnet add package EFCore.RichDomain
dotnet add package EFCore.RichDomain.Annotations
```

The generator package is a development dependency: `PrivateAssets="all"` keeps it from flowing to projects that reference yours. NuGet adds that setting for you when you install with the CLI or Visual Studio.

### Requirements

- **EF Core.** The test suite runs on EF Core 11. `[DeleteOrphans]` (which emits `[DeleteBehavior]`) and `[PrimaryKey]` need EF Core 7 or later.
- **A compiler at least as new as Roslyn 5.12**, which the generator is built against. The .NET 11 SDK works.
- **C# with nullable reference types.** Generated files use `#nullable enable`.
- Entity classes must be `partial`.
