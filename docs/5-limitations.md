# 5. Limitations

## The generator reads attributes only

The generator sees `[Key]`, `[PrimaryKey]`, `[ForeignKey]`, `[InverseProperty]`, `[Owned]` and its own attributes. **It never sees `OnModelCreating`.** Fluent configuration that changes keys or relationships (`HasKey`, `HasOne`/`WithMany`, `HasForeignKey`, `HasPrincipalKey`, `OwnsOne`) is invisible to it, and the generated code may not match EF's model.

Fluent configuration that doesn't change keys or relationships is fine: column types, indexes, table names, inheritance strategies, value conversions, query filters, delete behaviors, conventions.

## Primary keys only

Relationships must target the principal's primary key. Alternate keys (`HasPrincipalKey`) aren't supported. A `[ForeignKey]` that looks like one gives DDD009. A fluent-only `HasPrincipalKey` without `[ForeignKey]` can't be detected: don't combine it with `[GenerateNavigation]`.

Write alternate-key relationships by hand:

```csharp
public string CurrencyCode { get; private set; } = null!;
private Currency? _currency;                                     // no [GenerateNavigation]
public Currency Currency
{
    get => _currency!;
    private set { CurrencyCode = value.Code; _currency = value; }
}

// OnModelCreating
modelBuilder.Entity<Price>().HasOne(p => p.Currency).WithMany()
    .HasForeignKey(p => p.CurrencyCode).HasPrincipalKey(c => c.Code);
```

## Keys need properties

A referenced entity's key must be a CLR property. A shadow key gives DDD007, because the setter couldn't write the foreign key.

## Owned types

- `[Owned]` references are supported. Fluent-only `OwnsOne` isn't (DDD007).
- Owned collections (`OwnsMany`) aren't supported.

## Many-to-many with a payload

`link` inserts the implicit join row with default values for extra columns. To set them at creation, model the join entity explicitly (see [Many-to-many](3-reference/many-to-many.md#join-entities-with-a-payload)).

## Synchronous loading

- **Getters load synchronously** on first read: a blocking query. Use `Load{Name}Async()` in business code.
- **A one-to-one owner's setter loads** the current dependent synchronously when it isn't in memory. This is deliberate: it lets EF see the replaced dependent as an orphan. Load first in loops.
- Without MARS, SQL Server refuses a load while another query on the same context is still being read.

## One-to-one swaps

Swapping the dependents of two owners in one `SaveChanges` is refused by EF ([dotnet/efcore#1699](https://github.com/dotnet/efcore/issues/1699)). Use two saves in one transaction (see [One-to-one](3-reference/one-to-one.md#swaps)).

## TPT with per-subclass inverse collections

- Needs EF's `ForeignKeyPropertiesMappedToUnrelatedTables` warning suppressed, context-wide.
- The subclasses share one database constraint, so they can't have different delete behaviors.

## Untracked and detached entities

- An entity created in code and not yet added has no `_context`: its navigations don't load and return what's in memory. That's by design.
- Entities from `AsNoTracking` queries and detached entities aren't covered by the test suite. Load what you need with `Include`.
- An entity serialized and deserialized (for example in a web API) loses its `_context` and loaded state. Map entities to DTOs at the boundary.

## Language and model requirements

- Entities must be `partial` classes with `[ModelEntity]`. Records and structs aren't supported.
- Navigation fields must follow the naming rule (`_name` → `Name`); a hand-written member with the generated name conflicts.
- Collection fields must be initialized inline (DDD002).
- Add/remove and link/unlink are generated only when the element type is a `[ModelEntity]`.
- Only navigations between `[ModelEntity]` classes of the **same compilation** are paired. An entity in another project is treated as an unrelated type.

## Generation scope

The generator collects every `[ModelEntity]` class in the project and regenerates all entity files when any of them changes. In very large models, expect the IDE to take a moment after an edit to an entity.
