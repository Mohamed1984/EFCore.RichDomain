# One-to-one

A reference on each side, paired with each other. One side, the **dependent**, holds the foreign key. The other is the **owner** (EF calls it the principal).

```csharp
[ModelEntity] public partial class Citizen
{
    [Key] public int Id { get; private set; }

    [GenerateNavigation] internal Passport? _passport;            // owner's side: no foreign key
}

[ModelEntity] public partial class Passport
{
    public Passport(Citizen citizen, string number) { Citizen = citizen; Number = number; }

    [Key] public int Id { get; private set; }
    public string Number { get; private set; } = "";

    [GenerateNavigation, ForeignKey("CitizenId"), DeleteOrphans]
    internal Citizen _citizen = null!;                           // dependent's side: CitizenId
}
```

## Choosing the dependent

**Put `[ForeignKey]` on the dependent's reference to its owner**, and only there:
- The dependent gets the foreign-key property (`CitizenId`). The owner gets none.
- EF also reads the side from `[ForeignKey]`. On the owner's navigation, it would make the *owner* the dependent, with a shadow column.
- `[ForeignKey]` on neither side or on both gives **DDD008**.

The owner's field is usually nullable: a citizen may have no passport. The dependent's field may be required (`Citizen _citizen = null!`) or optional (`Citizen? _citizen`, which gives a nullable foreign key).

## Both setters keep both ends in step

All synchronization runs through the owner's setter:

```csharp
// Citizen (owner)
public Passport? Passport
{
    get { ... }
    internal set
    {
        var current = Passport;             // loads the current passport first (sync) if it isn't loaded
        if (ReferenceEquals(current, value)) return;
        _passport = value;
        _isPassportLoaded = true;
        if (value is not null)
            value.Citizen = this;           // the dependent writes its key and leaves its old owner
    }
}

// Passport (dependent)
public Citizen Citizen
{
    get { ... }
    internal set
    {
        _citizenId = value.Id;
        if (ReferenceEquals(_citizen, value)) { _isCitizenLoaded = true; return; }
        if (_citizen is { } oldOwner && ReferenceEquals(oldOwner._passport, this))
        {
            oldOwner._passport = null!;     // leave the old owner; its cleared value is final
            oldOwner._isPassportLoaded = true;
        }
        _citizen = value;
        _isCitizenLoaded = true;
        value.Passport = this;              // the owner's setter takes it; returns early on the way back
    }
}
```

So `new Passport(citizen, "X1")` sets `citizen.Passport`, and `citizen.Passport = other` sets `other.Citizen`.

**The owner's setter loads first.** If the owner's current dependent isn't in memory, the setter reads its own getter, which runs a synchronous query, so the replaced dependent is known and EF sees it as an orphan. There's no query after `LoadPassportAsync()`, after an `Include`, or for an owner that isn't tracked.

## What happens to a replaced dependent

**The generator deletes nothing.** A replaced dependent still points to its owner, so EF treats it as an orphan and applies the relationship's delete behavior at `SaveChanges`:

- **With `[DeleteOrphans]`** (ClientCascade), EF deletes the orphan. Also set:
  ```csharp
  using Microsoft.EntityFrameworkCore.ChangeTracking;

  ChangeTracker.DeleteOrphansTiming = CascadeTiming.OnSaveChanges;   // in the context's constructors
  ```
  With the default `Immediate` timing, a replaced dependent you then move to another owner is still deleted.
- **Without it**, a required relationship under Restrict refuses the replacement ("the association has been severed"). Move or delete the old dependent first.
- **An optional dependent** (`Citizen? _citizen`) is not deleted: EF clears its foreign key.

| Case | `[DeleteOrphans]` + OnSaveChanges | Restrict |
|---|---|---|
| replace a dependent (loaded or not) | old one deleted at save | refused |
| replace, **then** move the old one to another owner | moved, kept | refused |
| move or delete the old one **first** | works | works |
| replace a dependent added but not saved | never inserted | refused |
| delete the owner, dependent loaded | dependent deleted | refused |
| delete the owner, dependent not loaded | refused by the database | refused by the database |
| swap two dependents in one save | refused | refused |

## Costs

- **Hidden synchronous query.** Assigning to an owner whose dependent isn't loaded runs a query, once per owner. In a loop over many owners, `Include` the dependents or call `LoadPassportAsync()` first. Don't assign while a query on the same context is still being enumerated: without MARS, SQL Server refuses a second open reader.
- **ClientCascade also cascades owner deletes,** but only to a *loaded* dependent. EF ties both behaviors to one setting. An unloaded dependent is protected by the database constraint, which stays NO ACTION.
- **Until `SaveChanges`,** a replaced dependent is still in memory, for example in another entity's collection, with state Unchanged.
- **A deleted orphan's own dependents** follow their own delete behavior. Under Restrict, the save is refused until you handle them.
- **A dependent inserted concurrently** by another transaction between your load and your save is caught by the unique index on the foreign key at `SaveChanges`.

## Swaps

Swapping the dependents of two owners in one save is refused by EF, which has no cycle breaking ([dotnet/efcore#1699](https://github.com/dotnet/efcore/issues/1699)). Use two `SaveChanges` calls in one transaction:

```csharp
// in Passport: public void TransferTo(Citizen citizen) => Citizen = citizen;

await using var tx = await db.Database.BeginTransactionAsync();
passportB.TransferTo(temporaryOwner);   // a saved citizen without a passport; or delete and recreate one passport
await db.SaveChangesAsync();
passportA.TransferTo(citizenB);
passportB.TransferTo(citizenA);
await db.SaveChangesAsync();
await tx.CommitAsync();
```

## Analyzer rules (DDD006)

Assigning either side's field outside a constructor is an error. Assign the property.
