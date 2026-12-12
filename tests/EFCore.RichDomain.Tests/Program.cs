using System.Data.Common;
using System.Reflection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;

// Runtime checks of EFCore.RichDomain's output against EF Core (SQLite in memory).
// Each check prints PASS or FAIL; the exit code is the number of failures.

int fails = 0;
void Check(string name, bool ok) { Console.WriteLine($"  {(ok ? "PASS" : "FAIL")}  {name}"); if (!ok) fails++; }
void Expect<TException>(string name, Action action) where TException : Exception
{
    try { action(); Check(name + " (no exception)", false); }
    catch (TException) { Check(name, true); }
    catch (Exception e) { Check($"{name} (got {e.GetType().Name}: {e.Message.Split('\n')[0]})", false); }
}

// one open connection per scenario = one in-memory database shared by its contexts
async Task Scenario<T>(string title, Func<SqliteConnection, T> make, Func<Func<T>, Task> body) where T : DbContext
{
    Console.WriteLine($"== {title}");
    using var conn = new SqliteConnection("DataSource=:memory:"); conn.Open();
    try
    {
        using (var db = make(conn)) db.Database.EnsureCreated();
        await body(() => make(conn));
    }
    catch (Exception e) { Check($"no exception: {e.GetType().Name}: {e.Message.Split('\n')[0]}", false); }
}
string Cols(DbContext db, string table)
{
    using var cmd = db.Database.GetDbConnection().CreateCommand();
    cmd.CommandText = $"select group_concat(name, ',') from pragma_table_info('{table}')";
    return cmd.ExecuteScalar()?.ToString() ?? "";
}

// ---------------- B1: per-subclass references ----------------
Console.WriteLine("== B1 shape");
var vetProperty = typeof(Inh.Pet).GetProperty("Vet")!;
Check("Pet.Vet is declared once, on the base, not virtual", vetProperty.DeclaringType == typeof(Inh.Pet)
    && !vetProperty.GetMethod!.IsVirtual && typeof(Inh.Dog).GetProperty("Vet")!.DeclaringType == typeof(Inh.Pet));
var hook = typeof(Inh.Pet).GetMethod("OnVetChanged", BindingFlags.NonPublic | BindingFlags.Instance)!;
Check("Pet.OnVetChanged is an abstract hook; Dog overrides it", hook.IsAbstract
    && typeof(Inh.Dog).GetMethod("OnVetChanged", BindingFlags.NonPublic | BindingFlags.Instance)!.DeclaringType == typeof(Inh.Dog));
Check("Pet._vetId is private (only the base setter writes it)",
    typeof(Inh.Pet).GetField("_vetId", BindingFlags.NonPublic | BindingFlags.Instance)!.IsPrivate);

foreach (var strategy in new[] { "TPH", "TPT", "TPC" })
{
    await Scenario($"B1 per-subclass references, {strategy}", c => new InhCtx(c, strategy, suppress: true), async New =>
    {
        int ann, bob;
        using (var db = New())
        {
            var a = new Inh.Person("Ann"); var b = new Inh.Person("Bob"); var v = new Inh.Vet("V");
            var d = new Inh.Dog(1, a); var k = new Inh.Cat(2, a);
            d.AssignVet(v); k.AssignVet(v);
            Check("in memory: owner's set and vet's typed sets filled", a.Pets.Count == 2 && v.Dogs.Contains(d) && v.Cats.Contains(k) && v.Dogs.Count == 1);
            db.AddRange(a, b, v); await db.SaveChangesAsync();
            Check("FK fields filled after save", d.OwnerId == a.Id && d.VetId == v.Id && a.Id > 0);
            ann = a.Id; bob = b.Id;
        }
        using (var db = New())
        {
            var d = db.Set<Inh.Dog>().Single();
            Check("reload: FK property read", d.OwnerId == ann && d.VetId != null);
            var v = db.Set<Inh.Vet>().Single();
            Check("typed per-subclass collections load", (await v.LoadDogsAsync()).Count == 1 && (await v.LoadCatsAsync()).Count == 1);
            Check("lazy reference from the base", (await d.LoadVetAsync())?.Name == "V");
            var bob1 = db.Set<Inh.Person>().Single(p => p.Id == bob);
            d.MoveTo(bob1);
            d.AssignVet(null);
            Check("unassign: hook removes from the typed set, FK cleared before save", !v.Dogs.Contains(d) && v.Cats.Count == 1 && d.VetId == null);
            await db.SaveChangesAsync();
        }
        using (var db = New())
        {
            var d = db.Set<Inh.Dog>().Single();
            Check("move and vet removal persisted", d.OwnerId == bob && d.VetId == null);
        }
    });
}
Console.WriteLine("== B1 TPT without the warning suppression");
using (var conn = new SqliteConnection("DataSource=:memory:"))
{
    conn.Open();
    using var db = new InhCtx(conn, "TPT", suppress: false);
    Expect<InvalidOperationException>("EF raises ForeignKeyPropertiesMappedToUnrelatedTables", () => db.Database.EnsureCreated());
}

await Scenario("B1 unmapped base (the app's shape)", c => new UnmappedCtx(c), async New =>
{
    using (var db = New())
    {
        var s = new Unmapped.Stable("S"); var h = new Unmapped.Horse(); var p = new Unmapped.Pony();
        h.Keep(s); p.Keep(s);
        Check("typed sets filled through the hook", s.Horses.Contains(h) && s.Ponies.Contains(p) && s.Horses.Count == 1);
        db.AddRange(s, h, p); await db.SaveChangesAsync();
        Check("tables: Horses and Ponies each carry StableId", Cols(db, "Horses").Contains("StableId") && Cols(db, "Ponies").Contains("StableId"));
    }
    using (var db = New())
    {
        var s = db.Set<Unmapped.Stable>().Single();
        Check("typed sets load", (await s.LoadHorsesAsync()).Count == 1 && (await s.LoadPoniesAsync()).Count == 1);
        var h = s.Horses.Single(); h.Keep(null);
        Check("unassign leaves the other subclass alone", s.Horses.Count == 0 && s.Ponies.Count == 1);
        await db.SaveChangesAsync();
    }
    using (var db = New())
        Check("persisted", db.Set<Unmapped.Horse>().Single().StableId == null && db.Set<Unmapped.Pony>().Single().StableId != null);
});

// ---------------- B2: one-to-one ----------------
Console.WriteLine("== B2 shape");
Check("Citizen has no PassportId (the owner holds no key)", typeof(OneD.Citizen).GetProperty("PassportId") is null);
Check("Passport.CitizenId is generated, with a private setter",
    typeof(OneD.Passport).GetProperty("CitizenId") is { } cid && cid.SetMethod is { IsPrivate: true } && cid.PropertyType == typeof(int));
Check("[DeleteOrphans] puts [DeleteBehavior(ClientCascade)] on Passport.Citizen",
    typeof(OneD.Passport).GetProperty("Citizen")!.GetCustomAttribute<DeleteBehaviorAttribute>()?.Behavior == DeleteBehavior.ClientCascade);
using (var conn = new SqliteConnection("DataSource=:memory:"))
{
    conn.Open();
    using var d1 = new OneDCtx(conn); using var r1 = new OneRCtx(conn);
    var fkD = d1.Model.FindEntityType(typeof(OneD.Passport))!.GetForeignKeys().Single(f => f.PrincipalEntityType.ClrType == typeof(OneD.Citizen));
    var fkR = r1.Model.FindEntityType(typeof(OneR.Passport))!.GetForeignKeys().Single();
    Check("EF model: dependent Passport, unique, ClientCascade despite the Restrict convention",
        fkD.DeclaringEntityType.ClrType == typeof(OneD.Passport) && fkD.IsUnique && fkD.DeleteBehavior == DeleteBehavior.ClientCascade);
    Check("EF model without [DeleteOrphans]: Restrict", fkR.DeleteBehavior == DeleteBehavior.Restrict && fkR.IsUnique);
    d1.Database.EnsureCreated();
    Check("columns: Citizens has no PassportId", !Cols(d1, "Citizens").Contains("PassportId"));
}

// seed: A has P1, B has P9, C has none; all in country X
async Task SeedD(Func<OneDCtx> New)
{
    using var db = New();
    var x = new OneD.Country("X"); var a = new OneD.Citizen("A"); var b = new OneD.Citizen("B"); var c = new OneD.Citizen("C");
    var p1 = new OneD.Passport(a, x, "P1"); var p9 = new OneD.Passport(b, x, "P9");
    db.AddRange(x, a, b, c); await db.SaveChangesAsync();
}
string DbD(Func<OneDCtx> New)
{
    using var db = New();
    return string.Join(", ", db.Set<OneD.Passport>().Include(p => p.Citizen).OrderBy(p => p.Number).AsEnumerable()
        .Select(p => $"{p.Number}->{p.Citizen.Name}"));
}
OneD.Citizen GetD(OneDCtx db, string name, bool include = true) =>
    include ? db.Set<OneD.Citizen>().Include(c => c.Passport).Single(c => c.Name == name) : db.Set<OneD.Citizen>().Single(c => c.Name == name);

await Scenario("B2 in memory", c => new OneDCtx(c), async New =>
{
    var x = new OneD.Country("X"); var a = new OneD.Citizen("A"); var b = new OneD.Citizen("B");
    var p1 = new OneD.Passport(a, x, "P1");
    Check("new Passport(a, …) sets a.Passport", ReferenceEquals(a.Passport, p1) && ReferenceEquals(p1.Citizen, a));
    var p2 = new OneD.Passport(b, x, "P2");
    a.Passport = p2;
    Check("a.Passport = p2: p2 moves from B to A, B is cleared", ReferenceEquals(p2.Citizen, a) && b.Passport is null && ReferenceEquals(a.Passport, p2));
    p1.GetType();   // p1 is now an orphan of A (still pointing at it): EF decides at save
    Check("the replaced passport still points at its old owner (EF sees an orphan)", ReferenceEquals(p1.Citizen, a));
});

await Scenario("B2 [DeleteOrphans] + OnSaveChanges: replace, passport loaded", c => new OneDCtx(c), async New =>
{
    await SeedD(New);
    using (var db = New())
    {
        var x = db.Set<OneD.Country>().Include(c => c.Passports).Single(); var a = GetD(db, "A");
        var p2 = new OneD.Passport(a, x, "P2"); db.Add(p2);
        Check("before save: P1 still in the country's set", x.Passports.Count == 3);
        await db.SaveChangesAsync();
        Check("after save: the country's set has no P1; A.Passport = P2", x.Passports.Select(p => p.Number).OrderBy(n => n).SequenceEqual(new[] { "P2", "P9" }) && a.Passport!.Number == "P2");
    }
    Check("database: P1 deleted", DbD(New) == "P2->A, P9->B");
});

await Scenario("B2 replace, passport NOT loaded: the setter loads it (one query)", c => new OneDCtx(c), async New =>
{
    await SeedD(New);
    using (var db = New())
    {
        var x = db.Set<OneD.Country>().Single(); var a = GetD(db, "A", include: false);
        var before = db.Queries.Count;
        var p2 = new OneD.Passport(a, x, "P2"); db.Add(p2);
        Check("one query, for A's current passport", db.Queries.Count - before == 1 && db.Queries.Last().Contains("FROM \"Passport\""));
        await db.SaveChangesAsync();
    }
    Check("database: P1 deleted", DbD(New) == "P2->A, P9->B");
});

foreach (var how in new[] { "LoadPassportAsync()", "Include" })
    await Scenario($"B2 replace after {how}: no query in the setter", c => new OneDCtx(c), async New =>
    {
        await SeedD(New);
        using var db = New();
        var x = db.Set<OneD.Country>().Single();
        var a = how == "Include" ? GetD(db, "A") : GetD(db, "A", include: false);
        if (how != "Include") await a.LoadPassportAsync();
        var before = db.Queries.Count;
        var p2 = new OneD.Passport(a, x, "P2"); db.Add(p2);
        Check("no query", db.Queries.Count == before);
    });

await Scenario("B2 replace, then move the old passport to C", c => new OneDCtx(c), async New =>
{
    await SeedD(New);
    using (var db = New())
    {
        var x = db.Set<OneD.Country>().Single(); var a = GetD(db, "A"); var c = GetD(db, "C");
        var p1 = a.Passport!;
        db.Add(new OneD.Passport(a, x, "P2"));
        c.Passport = p1;
        await db.SaveChangesAsync();
    }
    Check("database: P1->C, P2->A", DbD(New) == "P1->C, P2->A, P9->B");
});

await Scenario("B2 move the old passport first, then replace", c => new OneDCtx(c), async New =>
{
    await SeedD(New);
    using (var db = New())
    {
        var x = db.Set<OneD.Country>().Single(); var a = GetD(db, "A"); var c = GetD(db, "C");
        a.Passport!.GetType();
        var p1 = a.Passport!; c.Passport = p1;
        Check("A is cleared in memory", a.Passport is null);
        db.Add(new OneD.Passport(a, x, "P2"));
        await db.SaveChangesAsync();
    }
    Check("database: P1->C, P2->A", DbD(New) == "P1->C, P2->A, P9->B");
});

await Scenario("B2 passport given to a citizen who has one (dependent's setter)", c => new OneDCtx(c), async New =>
{
    await SeedD(New);
    using (var db = New())
    {
        var a = GetD(db, "A"); var b = GetD(db, "B", include: false);
        var p1 = a.Passport!;
        b.Passport = p1;
        Check("in memory: B.Passport = P1, A cleared, P1.CitizenId = B", ReferenceEquals(b.Passport, p1) && a.Passport is null && p1.CitizenId == b.Id);
        await db.SaveChangesAsync();
    }
    Check("database: B's P9 deleted, P1->B", DbD(New) == "P1->B");
});

await Scenario("B2 an Added passport replaced before save", c => new OneDCtx(c), async New =>
{
    await SeedD(New);
    using (var db = New())
    {
        var x = db.Set<OneD.Country>().Single(); var c = GetD(db, "C");
        db.Add(new OneD.Passport(c, x, "Pa"));
        db.Add(new OneD.Passport(c, x, "Pb"));
        await db.SaveChangesAsync();
    }
    Check("database: Pa never inserted", DbD(New) == "P1->A, P9->B, Pb->C");
});

await Scenario("B2 delete the owner", c => new OneDCtx(c), async New =>
{
    await SeedD(New);
    using (var db = New()) { db.Remove(GetD(db, "A")); await db.SaveChangesAsync(); }
    Check("loaded passport deleted with its owner (ClientCascade)", DbD(New) == "P9->B");
    using (var db = New())
    {
        db.Remove(GetD(db, "B", include: false));
        try { await db.SaveChangesAsync(); Check("unloaded passport: the database refuses", false); }
        catch (DbUpdateException) { Check("unloaded passport: the database refuses", true); }
    }
});

await Scenario("B2 swap two passports in one save", c => new OneDCtx(c), async New =>
{
    await SeedD(New);
    using (var db = New())
    {
        var a = GetD(db, "A"); var b = GetD(db, "B");
        var p1 = a.Passport!; var p9 = b.Passport!;
        b.Passport = p1; a.Passport = p9;
        try { await db.SaveChangesAsync(); Check("refused", false); }
        catch (InvalidOperationException) { Check("refused", true); }
    }
    Check("nothing lost", DbD(New) == "P1->A, P9->B");
});

await Scenario("B2 generated Remove on the country's set", c => new OneDCtx(c), async New =>
{
    await SeedD(New);
    using (var db = New())
    {
        var x = db.Set<OneD.Country>().Include(c => c.Passports).Single(); var a = GetD(db, "A");
        x.RemovePassport(a.Passport!);
        await db.SaveChangesAsync();
        Check("A.Passport cleared at save", a.Passport is null);
    }
    Check("database: P1 deleted", DbD(New) == "P9->B");
});

await Scenario("B2 Restrict (no [DeleteOrphans]): replacing a saved passport", c => new OneRCtx(c), async New =>
{
    using (var db = New())
    {
        var a = new OneR.Citizen("A"); _ = new OneR.Passport(a, "P1");
        db.Add(a); await db.SaveChangesAsync();
    }
    using (var db = New())
    {
        var a = db.Set<OneR.Citizen>().Single();
        // the default Immediate timing refuses as soon as EF sees the orphan (here at Add)
        try { db.Add(new OneR.Passport(a, "P2")); await db.SaveChangesAsync(); Check("refused (association severed)", false); }
        catch (InvalidOperationException e) { Check("refused (association severed)", e.Message.Contains("severed")); }
    }
});

await Scenario("B2 optional dependent (nullable foreign key)", c => new OneNCtx(c), async New =>
{
    Check("Passport.CitizenId is int?", typeof(OneN.Passport).GetProperty("CitizenId")!.PropertyType == typeof(int?));
    using (var db = New())
    {
        var a = new OneN.Citizen("A"); var p1 = new OneN.Passport(a, "P1");
        Check("in memory: both ends set", ReferenceEquals(a.Passport, p1));
        db.Add(a); await db.SaveChangesAsync();
    }
    using (var db = New())
    {
        var a = db.Set<OneN.Citizen>().Single();
        db.Add(new OneN.Passport(a, "P2"));                  // the setter loads P1; EF clears its key (optional)
        await db.SaveChangesAsync();
    }
    using (var db = New())
    {
        var rows = db.Set<OneN.Passport>().OrderBy(p => p.Number).Select(p => p.Number + "->" + (p.CitizenId == null ? "null" : "A")).ToList();
        Check("replace: the old passport is kept, its key cleared", string.Join(", ", rows) == "P1->null, P2->A");
        var a = db.Set<OneN.Citizen>().Include(c => c.Passport).Single();
        a.Passport!.Release();
        Check("release: owner cleared in memory, key null", a.Passport is null && db.Set<OneN.Passport>().Local.All(p => p.CitizenId == null));
        await db.SaveChangesAsync();
    }
    using (var db = New())
        Check("persisted", db.Set<OneN.Passport>().All(p => p.CitizenId == null));
});

// ---------------- B4, B5 ----------------
await Scenario("B4 key by convention {Type}Id", c => new ConvCtx(c), async New =>
{
    Check("Review.BookId is a generated property", typeof(Conv.Review).GetProperty("BookId") is not null);
    using (var db = New())
    {
        var b1 = new Conv.Book("One"); var b2 = new Conv.Book("Two"); var r = new Conv.Review(b1);
        db.AddRange(b1, b2); await db.SaveChangesAsync();
        Check("EF maps BookId as a CLR property (not shadow)",
            !db.Model.FindEntityType(typeof(Conv.Review))!.GetForeignKeys().Single().Properties.Single().IsShadowProperty());
        r.MoveTo(b2);
        Check("move: FK follows before save", r.BookId == b2.BookId && b2.Reviews.Contains(r) && !b1.Reviews.Contains(r));
        await db.SaveChangesAsync();
    }
    using (var db = New())
        Check("persisted", db.Set<Conv.Review>().Single().BookId == db.Set<Conv.Book>().Single(b => b.Title == "Two").BookId);
});

await Scenario("B5 owned reference", c => new OwnCtx(c), async New =>
{
    Check("no AddressId property", typeof(Own.Customer).GetProperty("AddressId") is null);
    using (var db = New()) { db.Add(new Own.Customer(new Own.Address { City = "Cairo" })); await db.SaveChangesAsync(); }
    using (var db = New())
    {
        var c = db.Set<Own.Customer>().Single();
        Check("owned value loads", (await c.LoadAddressAsync()).City == "Cairo");
        c.Relocate(new Own.Address { City = "Fayoum" }); await db.SaveChangesAsync();
    }
    using (var db = New())
        Check("replacing it persists", db.Set<Own.Customer>().Single().Address.City == "Fayoum");
});

Console.WriteLine(fails == 0 ? "ALL PASS" : $"{fails} FAILED");
return fails;

// ---------------- contexts ----------------

/// <summary>The app's convention: every relationship Restrict (an attribute or explicit setting still wins).</summary>
sealed class RestrictDeletesConvention : IModelFinalizingConvention
{
    public void ProcessModelFinalizing(IConventionModelBuilder modelBuilder, IConventionContext<IConventionModelBuilder> context)
    {
        foreach (var fk in modelBuilder.Metadata.GetEntityTypes().SelectMany(t => t.GetDeclaredForeignKeys()).ToList())
            if (!fk.IsOwnership)
                fk.Builder.OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>Records the SQL of every query, to count the setter's loads.</summary>
sealed class QueryLog : DbCommandInterceptor
{
    public List<string> Commands { get; } = new();
    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    { Commands.Add(command.CommandText); return result; }
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken ct = default)
    { Commands.Add(command.CommandText); return ValueTask.FromResult(result); }
}

abstract class TestCtx(SqliteConnection c) : DbContext
{
    private readonly QueryLog _log = new();
    public IReadOnlyList<string> Queries => _log.Commands.Where(q => q.TrimStart().StartsWith("SELECT")).ToList();
    protected override void OnConfiguring(DbContextOptionsBuilder o) => Configure(o.UseSqlite(c).AddInterceptors(_log));
    protected virtual void Configure(DbContextOptionsBuilder o) { }
    protected override void ConfigureConventions(ModelConfigurationBuilder b) => b.Conventions.Add(_ => new RestrictDeletesConvention());
}

sealed class InhCtx(SqliteConnection c, string strategy, bool suppress) : TestCtx(c)
{
    public string Key => strategy + suppress;
    protected override void Configure(DbContextOptionsBuilder o) => o
        .ReplaceService<Microsoft.EntityFrameworkCore.Infrastructure.IModelCacheKeyFactory, KeyFactory>()
        .ConfigureWarnings(w => { if (suppress) w.Ignore(RelationalEventId.ForeignKeyPropertiesMappedToUnrelatedTables); });
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Inh.Person>(); b.Entity<Inh.Vet>(); b.Entity<Inh.Dog>(); b.Entity<Inh.Cat>();
        var pet = b.Entity<Inh.Pet>(); pet.Property(p => p.Id).ValueGeneratedNever();
        if (strategy == "TPT") { pet.UseTptMappingStrategy().ToTable("Pets"); b.Entity<Inh.Dog>().ToTable("Dogs"); b.Entity<Inh.Cat>().ToTable("Cats"); }
        if (strategy == "TPC") { pet.UseTpcMappingStrategy(); b.Entity<Inh.Dog>().ToTable("Dogs"); b.Entity<Inh.Cat>().ToTable("Cats"); }
        if (strategy == "TPH") pet.ToTable("Pets");
    }
    sealed class KeyFactory : Microsoft.EntityFrameworkCore.Infrastructure.IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => (context.GetType(), ((InhCtx)context).Key, designTime);
    }
}
sealed class UnmappedCtx(SqliteConnection c) : TestCtx(c)
{
    protected override void OnModelCreating(ModelBuilder b) { b.Entity<Unmapped.Stable>(); b.Entity<Unmapped.Horse>(); b.Entity<Unmapped.Pony>(); }
}
sealed class OneDCtx : TestCtx
{
    public OneDCtx(SqliteConnection c) : base(c) => ChangeTracker.DeleteOrphansTiming = CascadeTiming.OnSaveChanges;
    protected override void OnModelCreating(ModelBuilder b) { b.Entity<OneD.Country>(); b.Entity<OneD.Citizen>(); b.Entity<OneD.Passport>(); }
}
sealed class OneRCtx(SqliteConnection c) : TestCtx(c)
{
    protected override void OnModelCreating(ModelBuilder b) { b.Entity<OneR.Citizen>(); b.Entity<OneR.Passport>(); }
}
sealed class OneNCtx(SqliteConnection c) : TestCtx(c)
{
    protected override void OnModelCreating(ModelBuilder b) { b.Entity<OneN.Citizen>(); b.Entity<OneN.Passport>(); }
}
sealed class ConvCtx(SqliteConnection c) : TestCtx(c)
{
    protected override void OnModelCreating(ModelBuilder b) { b.Entity<Conv.Book>(); b.Entity<Conv.Review>(); }
}
sealed class OwnCtx(SqliteConnection c) : TestCtx(c)
{
    protected override void OnModelCreating(ModelBuilder b) => b.Entity<Own.Customer>();
}
