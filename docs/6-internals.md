# 6. Internals

This page describes how the generator and the analyzer work, for contributors and for readers who want to know exactly what the generated code relies on.

## Repository layout

```
src/
  EFCore.RichDomain/                  the generator and the analyzer (netstandard2.0, Roslyn component)
    ForeignKeyNavigationGenerator.cs  entry point: extraction, validation, emission
    DirectWriteAnalyzer.cs            DDD006
    Model/                            EntityModel, NavigationField, ConstructorSignature, EntityGraph
    Emitters/                         one emitter per kind of generated member
    Diagnostics/Descriptors.cs        DDD001–DDD010
  EFCore.RichDomain.Annotations/      the attributes (netstandard2.0)
tests/
  EFCore.RichDomain.Tests/            runtime checks against EF Core on SQLite in memory
  EFCore.RichDomain.DiagnosticTests/  one build per expected diagnostic
samples/
  EFCore.RichDomain.Sample/
```

## Two components, one model

```mermaid
flowchart LR
    A["[ModelEntity] classes"] --> B["ExtractEntity<br/>EntityModel + NavigationField"]
    B --> C["EntityGraph.Build"]
    C --> D["Validate<br/>DDD001–005, 007–010"]
    C --> E["ClassSourceBuilder<br/>+ emitters"]
    E --> F["{Namespace}.{Class}.g.cs"]
    C --> G["DirectWriteAnalyzer<br/>DDD006"]
```

- **`ForeignKeyNavigationGenerator`** is an `IIncrementalGenerator`. It finds the entities, builds the graph, reports diagnostics and emits one file per entity.
- **`DirectWriteAnalyzer`** is a `DiagnosticAnalyzer`. It builds the same graph from the compilation, with the same `ExtractEntity`, and checks hand-written code. It's an analyzer because only analyzers see the compilation *including* generated code. That's how it resolves receivers such as `var year = await LoadAcademicYearAsync(); year._terms.Add(t);`, which a generator can't.

## Stage 1: extraction

`context.SyntaxProvider.ForAttributeWithMetadataName("EFCore.RichDomain.Annotations.ModelEntityAttribute", ...)` yields each `[ModelEntity]` class declaration. `ExtractEntity` turns it into an immutable `EntityModel`:

| `EntityModel` member | Source |
|---|---|
| `FullName`, `Namespace`, `ClassName` | the symbol |
| `PrimaryKeyColumns` | `DiscoverKey`: `[PrimaryKey]`/`[Key]` on the type or a base, else a property `Id`/`{Type}Id`, else `Id` |
| `Navigations` | one `NavigationField` per `[GenerateNavigation]` field |
| `Constructors` | parameter types, and the fields each constructor assigns |
| `BaseEntityFullName` | the nearest base class with `[ModelEntity]` |
| `IsSealed`, `IsAbstract`, `MemberNames` | the symbol; member names of the class and its bases, to detect clashes |

`NavigationField` captures everything later stages need about one field:
- its name, element type, and whether it's a collection (`ResolveType` recognizes `HashSet<T>`, `List<T>` and the common collection interfaces);
- nullability, accessibility (which becomes the setter modifier), and whether a collection is initialized inline;
- the attributes valid on a property, rendered as text to copy onto the generated property (`ExtractPropertyAttributes`);
- `[InverseProperty]` name, `[ForeignKey]` columns (or the implicit `{Property}{KeyPart}` names), and the principal's key columns and their CLR types;
- `TargetIsOwned`, `HasDeleteOrphans`, and `AlternateKeyProperty`. The last one is DDD009's heuristic: a `[ForeignKey]` column named `{navigation}{X}`, where `X` is a non-key property of the principal.

The extraction transform runs per class. Everything after it runs on the collected array (`entities.Collect()`), because pairing needs the whole model.

## Stage 2: the entity graph

`EntityGraph` indexes entities by full name and answers relationship questions.

**`FindInverse(entity, nav)`** pairs navigations the way EF Core does:
1. `[InverseProperty]` on this navigation names the inverse;
2. otherwise an `[InverseProperty]` on the other side naming this navigation (the element type picks between candidates in subclasses);
3. otherwise the convention: exactly one unannotated ("free") navigation in each direction between the two types.

Inherited navigations take part (`AllNavigations` walks the `[ModelEntity]` bases).

On top of that:
- **`InversesOf(declaring, nav)`**: the inverse, or when the declaring class doesn't pair the navigation itself, one inverse per derived entity that does (the per-subclass case).
- **`IsPerSubclass(declaring, nav)`**: true when the inverses differ per subclass. References get `On{Name}Changed` hooks; `[GenerateAddRemove]` many-to-many collections get abstract or virtual link/unlink.
- **`InheritedPerSubclass(entity)`**: the per-subclass members a concrete subclass must override.
- **`OneToOne(entity, nav)`**: `None`, `Dependent` (this field has `[ForeignKey]`), `Principal` (the other has), or `Ambiguous` (neither or both; DDD008).

## Stage 3: validation

| Check | Diagnostics |
|---|---|
| `[GenerateAddRemove]` on references; collections without an inline initializer | DDD001, DDD002 |
| `ValidateSingleWriterPerNavigation`: records which generated `addTo` methods write which collections, own and siblings | DDD003 |
| `ValidatePairing`: `[InverseProperty]` names a navigation that points back; references with ambiguous inverses | DDD005, DDD004 |
| `ForeignKeyPropertyEmitter.Plan(...).Skipped`: columns that get no property | DDD007 |
| `ValidateOneToOne` | DDD008, DDD010 |
| `AlternateKeyProperty` set | DDD009 |

Generation still runs after errors. The errors fail the build, and the generated code is never used.

## Stage 4: emission

`ClassSourceBuilder.Build` writes one file per entity, named `{Namespace}.{Class}.g.cs`, in this order:

1. the header: `// <auto-generated />`, `#nullable enable`, usings, `#pragma warning disable CS0618`;
2. `partial class {Class}`;
3. `DbContextCtorEmitter`: the constructor, and `_context` on root entities;
4. for each navigation: `ReferenceNavigationEmitter` or `CollectionNavigationEmitter`;
5. `ForeignKeyPropertyEmitter`: foreign-key fields and properties;
6. `AddRemoveEmitter`, for each `[GenerateAddRemove]` collection;
7. overrides of inherited per-subclass members: `On{Name}Changed` hooks, and link/unlink.

| Emitter | Generates | Notes |
|---|---|---|
| `DbContextCtorEmitter` | `protected/private X(DbContext)`, `internal DbContext? _context` | derived entities chain to `base(context)` |
| `ReferenceNavigationEmitter` | property, `LoadXAsync`, `XIfLoaded`, loaded flag, hooks | the setter logic depends on the relationship kind (below) |
| `CollectionNavigationEmitter` | read-only property, `LoadXsAsync`, loaded flag | relies on EF's collection loading and identity map |
| `ForeignKeyPropertyEmitter` | `_xId` field + `XId` property per column | `Plan` decides columns and types; `Writes` gives the setter statements; `CarriesForeignKey` excludes collections, owned targets, alternate keys and one-to-one owners |
| `AddRemoveEmitter` | `addTo`/`removeFrom` or `link`/`unlinkAsync` | `ResolveSiblings` finds the element's other parents' collections, reached through `XIfLoaded` so they never load |
| `InverseEmitter` | `{target}.{field}.Add/Remove(this);` lines | shared by setters, hooks and link/unlink |
| `IndentedWriter` | indentation helper | |

## How the generated code cooperates with EF Core

**Constructor and service property.** EF binds the `DbContext` parameter of the generated constructor as a service, and treats `_context` as a service property: it sets the field when it materializes an entity and when it starts tracking one (`Add`, `Attach`). An entity built in code has `_context == null` until then, so its navigations don't load.

**Field access.** By convention EF maps the navigation property `Department` to the backing field `_department`, and reads and writes the field directly. Generated setter logic therefore never runs during materialization or fix-up. It runs only when your code assigns the property. EF still requires the property to have a setter to discover a reference navigation, which is one reason the setter exists.

**Attributes on properties.** EF reads mapping attributes (`[ForeignKey]`, `[InverseProperty]`, `[DeleteBehavior]`) from properties, not fields. The generator copies them from the field and adds its own (`[ForeignKey]` with explicit names where EF wouldn't bind by convention, `[DeleteBehavior(ClientCascade)]` for `[DeleteOrphans]`).

**Loaded flags.** A null field can mean "not loaded" or "loaded as null", so each navigation has `_isXLoaded`. The getter and loader query only when the flag is false, the field is null (references), and `_context` is set. They first check `context.Entry(this).Reference/Collection(...).IsLoaded`, so an `Include` or an EF load counts. **Every assignment sets the flag**: an assigned value, null included, is final and must never be replaced by a later lazy load.

**Foreign key first.** A reference setter writes its foreign-key fields before the unchanged check (`ReferenceEquals(_x, value)`). An optional reference assigned null while never loaded is "unchanged" (null to null), yet its stored key must become null. A setter never writes a primary-key column: EF refuses key changes, which is why identifying references get `init`.

**Collections and the identity map.** Collection loads use EF's own `Load`/`LoadAsync`. A query never replaces a tracked instance, and fix-up adds only rows new to the context. Items added or removed in memory before a load therefore survive it, with no manual merge.

**Removal.** `removeFrom{Name}` calls `child._context?.Remove(child)`, through the child's own context. A child never tracked has none, and there's nothing to delete.

### The one-to-one handshake

```mermaid
sequenceDiagram
    participant Code
    participant P2 as Passport P2 (new dependent)
    participant C as Citizen C (owner)
    participant P1 as Passport P1 (current dependent)
    Code->>P2: Citizen = C
    P2->>P2: write CitizenId, leave old owner, _citizen = C
    P2->>C: Passport = P2
    C->>C: read Passport (loads P1 if not loaded)
    C->>C: _passport = P2, loaded = true
    C->>P2: Citizen = C (returns early: already C)
    Note over P1: still points to C: an orphan for EF at SaveChanges
```

When the dependent leaves its old owner, it clears the owner's field **and sets the owner's loaded flag**. The owner's flag is `internal` for that reason. Otherwise the owner's getter would call `context.Entry(owner)`, whose local change detection would put the old dependent back.

### Per-subclass hooks

When `IsPerSubclass` holds for a reference, the base emits the full property, but replaces the inverse-collection lines with `On{Name}Changed(_x, value)`. That method is `private protected abstract` in an abstract base and `virtual` with an empty body otherwise. Each concrete subclass gets an override that updates its own typed collection. Only the base's setter writes the foreign key, so its field stays `private`.

## The analyzer

`DirectWriteAnalyzer` registers operation actions once per compilation, and builds the graph lazily on first need:

| Operation | Reported when |
|---|---|
| `Invocation` of `Add`, `Remove`, `Clear`, `RemoveWhere`, `UnionWith`, `ExceptWith`, `IntersectWith`, `SymmetricExceptWith` | the receiver is a `[GenerateNavigation]` collection field with an inverse |
| `SimpleAssignment` to a field, outside constructors | the field is a `[GenerateNavigation]` reference with an inverse collection, or a one-to-one reference |
| `SimpleAssignment`, compound assignments, `??=`, `++`, `--` | the target is a generated foreign-key property or field (declared only in a `.g.cs` file), constructors included |
| `Invocation` of a generated `On{Name}Changed` method | `{Name}` is a per-subclass reference: only the generated setter calls the hook |

`ConfigureGeneratedCodeAnalysis(None)` excludes generated files, so the generated code itself is never reported.

## Tests

- **Runtime tests** (`tests/EFCore.RichDomain.Tests`) are a console program. Each scenario creates a SQLite in-memory database, runs model operations, and checks the outcome: in-memory consistency, SQL issued (a command interceptor counts queries), and what `SaveChanges` does. The exit code is the number of failures.
- **Diagnostic tests** (`tests/EFCore.RichDomain.DiagnosticTests`): `Cases.cs` holds a clean model plus `#if CASE_...` blocks, one per diagnostic. `check-diagnostics.sh` builds once per case with `-p:Case=CASE_...` and checks that the expected ID is reported, and that the clean build has none.

To see generated code while developing, both test projects set `EmitCompilerGeneratedFiles` and write it under `obj/gen`.

## Adding a feature

1. Extract what you need into `NavigationField` or `EntityModel` (Stage 1).
2. Answer relationship questions in `EntityGraph` rather than in emitters.
3. Validate in `Validate`, and add a descriptor in `Descriptors.cs` (and to the analyzer's `SupportedDiagnostics` if the analyzer reports it).
4. Emit through an emitter. Keep `ClassSourceBuilder` a list of calls.
5. Add a runtime scenario, and for a new diagnostic a `CASE_...` block plus a line in `check-diagnostics.sh`.
6. Bump `PackageVersion`, and tag `v<version>` to release (see the repository README).
