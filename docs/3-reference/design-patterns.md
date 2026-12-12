# Design patterns

The generated code implements several well-known patterns. Knowing them helps you write the hand-written part of each entity so it fits. All of them serve the same [design philosophy](../1-overview.md#design-philosophy-write-the-model-as-if-every-entity-were-in-memory): business logic is written with OOP patterns, as if every entity were in memory.

## Aggregate and aggregate root (DDD)

An aggregate is a cluster of entities changed as one unit, through its root. The generator supports this directly:
- Collections are read-only from outside (`IReadOnlyCollection<T>`).
- Changing them takes generated `private` methods (`addTo`, `removeFrom`, `link`, `unlink`), which only the entity's own business methods can call.
- `removeFrom{Name}` deletes the child. A child of a one-to-many aggregate has no life outside its root.

```csharp
public partial class Order
{
    public OrderLine AddLine(Product product, int quantity)
    {
        if (quantity <= 0) throw new ValidationException("Quantity must be positive.");
        if (Status != OrderStatus.Open) throw new ValidationException("The order is closed.");
        return new OrderLine(this, product, quantity);   // the constructor's Order = this adds it to Lines
    }

    public void RemoveLine(OrderLine line) => removeFromLines(line);
}
```

## Factory method on the root

Give child entities `internal` constructors that take their parent, and create them only through a root method such as `Order.AddLine` above. The child can't exist without a parent, and the root validates before it's created.

## Encapsulated collection

The field is private or internal; the property is read-only; changes go through methods. This is the encapsulated-collection refactoring (Fowler), done for you, including the other end of the relationship.

## Bidirectional association kept consistent

Each generated setter, `addTo`, `removeFrom`, `link` and `unlink` updates both ends and the foreign key in the same call. Code never sees a state where `course.Department` and `department.Courses` disagree. EF Core alone repairs this only at `DetectChanges`.

## Lazy load, with an explicit async alternative

Each navigation offers two ways to load:
- **The getter** loads on first access, synchronously. This is the lazy-load pattern (Fowler's *ghost*/*virtual proxy*), but without proxies: the entity loads itself through its own `DbContext`.
- **`Load{Name}Async()`** loads explicitly and asynchronously. It's the one to use in business code.

Both load once, and both respect what's already in memory: an `Include`, an earlier load, or an assignment.

## Service injection into entities

EF Core passes the `DbContext` to the generated constructor and stores it in `_context`, as a [service property](https://learn.microsoft.com/ef/core/modeling/constructors#injecting-services). This is what lets an entity load its own relationships, and keeps loading code out of services.

## Unit of work

The `DbContext` stays the unit of work. Generated methods change memory only (plus `Remove` for deleted children), and nothing reaches the database before `SaveChanges`. A service method loads an aggregate, calls one business method and saves. No repository layer is needed for consistency.

## Identifying relationship

A reference whose foreign-key columns are all part of the primary key identifies the entity, and gets an `init` accessor: it's set once at construction and can't change afterwards. See [Many-to-one](many-to-one.md#identifying-references).

## Template method for subclass-specific inverses

When a base-class reference pairs with a different collection in each subclass, the base's setter calls the hook `On{Name}Changed(old, value)`, and each subclass implements it for its own collection. See [Inheritance](inheritance.md#per-subclass-inverse-collections).

## Value objects

Map value objects as `[Owned]` types. A `[GenerateNavigation]` reference to an owned type gets a property without a foreign key. Assigning a new instance replaces the value:

```csharp
public void Relocate(Address address) => Address = address;
```
