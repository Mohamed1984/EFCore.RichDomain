# EFCore.RichDomain

[![NuGet](https://img.shields.io/nuget/v/EFCore.RichDomain.svg?label=EFCore.RichDomain)](https://www.nuget.org/packages/EFCore.RichDomain)
[![NuGet](https://img.shields.io/nuget/v/EFCore.RichDomain.Annotations.svg?label=EFCore.RichDomain.Annotations)](https://www.nuget.org/packages/EFCore.RichDomain.Annotations)
[![CI](https://github.com/Mohamed1984/EFCore.RichDomain/actions/workflows/ci.yml/badge.svg)](https://github.com/Mohamed1984/EFCore.RichDomain/actions/workflows/ci.yml)

**Write EF Core business logic with plain OOP, as if every entity were already in memory.**

EFCore.RichDomain is a C# source generator. You declare relationships as private fields, and it writes the navigation code for you:
- related data loads the first time you touch it;
- both sides of a relationship and its foreign key stay in step immediately;
- an analyzer stops code that would break that consistency.

Your rules live in the entities, not in services that have to remember which `Include`s to write.

## Packages

| Package | What it is | Reference |
|---|---|---|
| [EFCore.RichDomain](https://www.nuget.org/packages/EFCore.RichDomain) | The source generator and analyzer. Compile time only; nothing ships with your app. | `PrivateAssets="all"` |
| [EFCore.RichDomain.Annotations](https://www.nuget.org/packages/EFCore.RichDomain.Annotations) | The attributes (`[ModelEntity]`, `[GenerateNavigation]`, …). | normal |

```bash
dotnet add package EFCore.RichDomain
dotnet add package EFCore.RichDomain.Annotations
```

```xml
<ItemGroup>
  <PackageReference Include="EFCore.RichDomain" Version="1.0.16" PrivateAssets="all" />
  <PackageReference Include="EFCore.RichDomain.Annotations" Version="1.0.4" />
</ItemGroup>
```

## The problem

Take a simple rule: *a post can move to another blog only if that blog isn't full.*

### With plain EF Core today

```csharp
public class Blog
{
    public int Id { get; set; }
    public int MaxPosts { get; set; } = 100;
    public List<Post> Posts { get; set; } = new();
}

public class Post
{
    public int Id { get; set; }
    public int BlogId { get; set; }
    public Blog Blog { get; set; } = null!;
}

// The rule lives in a service, because the entities can't load what they need.
public class PostService(BloggingContext db)
{
    public async Task MoveAsync(int postId, int targetBlogId)
    {
        var post = await db.Posts.SingleAsync(p => p.Id == postId);
        var target = await db.Blogs
            .Include(b => b.Posts)              // forget this and Posts is empty: the check silently passes
            .SingleAsync(b => b.Id == targetBlogId);

        if (target.Posts.Count >= target.MaxPosts)
            throw new InvalidOperationException("The blog is full.");

        post.Blog = target;                     // the old blog still lists the post, and BlogId is unchanged,
                                                // until EF runs DetectChanges
        await db.SaveChangesAsync();
    }
}
```

What goes wrong:
- **The rule is outside the model.** Public setters let any code write `post.BlogId = 42` and skip it.
- **Every caller must know what to load.** A missing `Include` doesn't fail; you just get an empty collection or a `null`.
- **The object graph is stale until `DetectChanges`.** Logic that runs before `SaveChanges` still finds the post in the old blog's `Posts` and the old value in `BlogId`.
- **Lazy-loading proxies** fix only the missing `Include`. They need public `virtual` navigations, load synchronously only, and still leave the graph stale until `DetectChanges`.

### With EFCore.RichDomain

```csharp
using EFCore.RichDomain.Annotations;

[ModelEntity]
public partial class Blog
{
    public Blog(string name, int maxPosts = 100) { Name = name; MaxPosts = maxPosts; }

    [Key] public int Id { get; private set; }
    public string Name { get; private set; } = "";
    public int MaxPosts { get; private set; }

    [GenerateNavigation, InverseProperty("Blog")]
    internal HashSet<Post> _posts = new();

    public Post Publish(string title) => new Post(this, title);

    // The rule lives in the entity that owns it.
    public async Task AcceptAsync(Post post)
    {
        var posts = await LoadPostsAsync();          // loads once, only if not in memory yet
        if (posts.Count >= MaxPosts)
            throw new InvalidOperationException("The blog is full.");
        post.MoveTo(this);
    }
}

[ModelEntity]
public partial class Post
{
    internal Post(Blog blog, string title) { Blog = blog; Title = title; }

    [Key] public int Id { get; private set; }
    public string Title { get; private set; } = "";

    [GenerateNavigation]
    internal Blog _blog = null!;

    internal void MoveTo(Blog blog) => Blog = blog;  // updates both blogs' Posts and BlogId, right now
}
```

The service shrinks to "load, ask, save":

```csharp
var post = await db.Posts.SingleAsync(p => p.Id == postId);
var target = await db.Blogs.SingleAsync(b => b.Id == targetBlogId);
await target.AcceptAsync(post);                      // no Include to remember
await db.SaveChangesAsync();
```

And the same rule runs in a unit test, with no database at all:

```csharp
var a = new Blog("A");
var b = new Blog("B");
var post = a.Publish("Hello");

await b.AcceptAsync(post);

Assert.Empty(a.Posts);          // already removed from the old blog
Assert.Same(b, post.Blog);
```

## Compared with what you use today

| | Plain EF Core | Lazy-loading proxies | **EFCore.RichDomain** |
|---|---|---|---|
| Related data | You `Include` it up front | Loads on access (sync) | Loads on access (sync), or `await LoadXAsync()` |
| Forgotten load | Silent empty or `null` | Handled | Handled |
| Other side and foreign key | Updated at `DetectChanges` | Updated at `DetectChanges` | **Updated immediately** |
| Encapsulation | Public setters | Public `virtual` navigations | Private fields, controlled setters |
| Protection | None | None | **Analyzer** rejects consistency-breaking writes |
| Runtime machinery | None | Proxy types, `virtual` | None: plain generated C#, no reflection |
| Unit tests without a database | Logic is in services | Hard (proxies) | Entities work in memory |

## What you write, what you get

You write a field and an attribute:

```csharp
[GenerateNavigation] internal Blog _blog = null!;
```

The generator adds:
- **`Blog`**: a property that loads on first read; its setter moves the post between blogs and writes `BlogId`.
- **`LoadBlogAsync()`**: the async way to load it, with optional `Include`s.
- **`BlogId`**: the foreign key, read-only to your code.
- **For collections:** a read-only `Posts`, and `LoadPostsAsync(filter)`.
- **With `[GenerateAddRemove]`:** non-public `addToPosts` / `removeFromPosts` helpers, or `linkTags` / `unlinkTagsAsync` for many-to-many.

EF reads the generated properties and their attributes as usual, so the relationships need no `OnModelCreating` code.

## Rules in brief

- Entities are `partial` and marked `[ModelEntity]`.
- Each relationship is a field with `[GenerateNavigation]`. Initialize collection fields inline (`= new()`).
- Make inverse fields `internal`, so the other entity's generated code can update them.
- Use `[InverseProperty]` when an entity has more than one relationship to the same type.
- The generator reads **attributes only**. Keys and relationships configured only in `OnModelCreating` are invisible to it.

## Learn more

The [documentation](https://github.com/Mohamed1984/EFCore.RichDomain/blob/main/docs/README.md) covers:
- [Overview](https://github.com/Mohamed1984/EFCore.RichDomain/blob/main/docs/1-overview.md): the design philosophy and the gaps it closes.
- [Quick start](https://github.com/Mohamed1984/EFCore.RichDomain/blob/main/docs/2-quick-start.md): a complete blog, posts and tags example.
- [Reference](https://github.com/Mohamed1984/EFCore.RichDomain/blob/main/docs/3-reference/README.md): every attribute; one-to-many, many-to-many and one-to-one; inheritance; diagnostics.
- [Best practices](https://github.com/Mohamed1984/EFCore.RichDomain/blob/main/docs/4-best-practices.md): structuring business logic in the model.
- [Limitations](https://github.com/Mohamed1984/EFCore.RichDomain/blob/main/docs/5-limitations.md) and [internals](https://github.com/Mohamed1984/EFCore.RichDomain/blob/main/docs/6-internals.md).

## Requirements

- EF Core 7 or later (tested on EF Core 11).
- A Roslyn 5.12 compiler or newer, such as the .NET 11 SDK.
- C# with nullable reference types enabled.

## Contributing

- Build the solution: `dotnet build EFCore.RichDomain.slnx`.
- Run the runtime tests: `dotnet run --project tests/EFCore.RichDomain.Tests`.
- Run the diagnostic tests: `bash tests/EFCore.RichDomain.DiagnosticTests/check-diagnostics.sh`.

CI runs all three on every push and pull request. Releases are published to nuget.org from a `v*` tag, using [trusted publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing).

## License

MIT. See [LICENSE](https://github.com/Mohamed1984/EFCore.RichDomain/blob/main/LICENSE).
