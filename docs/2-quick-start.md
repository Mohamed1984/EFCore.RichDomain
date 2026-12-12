# 2. Quick start

This example builds a small blogging model: a `Blog` has posts (one-to-many), and posts have tags (many-to-many).

## 1. Install

```bash
dotnet add package EFCore.RichDomain
dotnet add package EFCore.RichDomain.Annotations
dotnet add package Microsoft.EntityFrameworkCore.Sqlite
```

## 2. Write the model

```csharp
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using EFCore.RichDomain.Annotations;

namespace Blogging;

[ModelEntity]
public partial class Blog
{
    public Blog(string name) => Name = name;

    [Key] public int Id { get; private set; }
    public string Name { get; private set; } = "";

    [GenerateNavigation, GenerateAddRemove, InverseProperty("Blog")]
    internal HashSet<Post> _posts = new();

    public Post Publish(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("A post needs a title.", nameof(title));
        return new Post(this, title);   // Post's constructor sets Blog, which adds the post to Posts
    }

    public void Delete(Post post) => removeFromPosts(post);
}

[ModelEntity]
public partial class Post
{
    internal Post(Blog blog, string title)
    {
        Blog = blog;
        Title = title;
    }

    [Key] public int Id { get; private set; }
    public string Title { get; private set; } = "";

    [GenerateNavigation]
    internal Blog _blog = null!;

    [GenerateNavigation, GenerateAddRemove, InverseProperty("Posts")]
    internal HashSet<Tag> _tags = new();

    public void MoveTo(Blog other) => Blog = other;
    public bool AddTag(Tag tag) => linkTags(tag);
    public Task<bool> RemoveTagAsync(Tag tag) => unlinkTagsAsync(tag);
}

[ModelEntity]
public partial class Tag
{
    public Tag(string label) => Label = label;

    [Key] public int Id { get; private set; }
    public string Label { get; private set; } = "";

    [GenerateNavigation]
    internal HashSet<Post> _posts = new();
}
```

Rules this follows:
- Every entity is `partial` and marked `[ModelEntity]`.
- Each relationship is a field with `[GenerateNavigation]`. Its accessibility sets the generated setter's (an `internal` field gives an `internal set`). Collection fields are initialized inline.
- Inverse fields that the other entity's generated code updates (`_posts`, `_tags`) are `internal`.
- `[InverseProperty]` names the property on the other side (`Blog`, `Posts`). It's needed here because `Blog` and `Tag` both have collections of `Post`.
- Non-nullable properties are initialized inline (`= ""`, `= null!`). The generated `protected Blog(DbContext)` constructor that EF uses doesn't set them, so without that the compiler reports CS8618.

## 3. Write the context

No configuration is needed for the relationships: EF reads the attributes from the generated properties.

```csharp
public class BloggingContext(DbContextOptions<BloggingContext> options) : DbContext(options)
{
    public DbSet<Blog> Blogs => Set<Blog>();
    public DbSet<Post> Posts => Set<Post>();
    public DbSet<Tag> Tags => Set<Tag>();
}
```

## 4. Use it

```csharp
await using (var db = new BloggingContext(options))
{
    var engineering = new Blog("Engineering");
    var news = new Blog("News");
    var post = engineering.Publish("Hello, rich domain");
    var tag = new Tag("ef-core");
    post.AddTag(tag);

    // consistent before EF has seen any of it
    Console.WriteLine(engineering.Posts.Count);   // 1
    Console.WriteLine(tag.Posts.Count);           // 1

    post.MoveTo(news);
    Console.WriteLine(engineering.Posts.Count);   // 0
    Console.WriteLine(news.Posts.Count);          // 1

    db.Blogs.AddRange(engineering, news);
    await db.SaveChangesAsync();                  // inserts both blogs, the post, the tag and the join row
    Console.WriteLine(post.BlogId == news.Id);    // True
}

await using (var db = new BloggingContext(options))
{
    var news = await db.Blogs.SingleAsync(b => b.Name == "News");
    var post = (await news.LoadPostsAsync()).Single();   // loads the blog's posts, once
    var tag = await db.Tags.SingleAsync();

    await post.RemoveTagAsync(tag);   // loads just this pair if needed, then unlinks it
    news.Delete(post);                // removes the post from Posts and marks it Deleted
    await db.SaveChangesAsync();
}
```

## What was generated

Generated files show in Visual Studio under *Dependencies > Analyzers > EFCore.RichDomain*. To write them to disk, add this to the project file:

```xml
<PropertyGroup>
  <EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>
  <CompilerGeneratedFilesOutputPath>obj/gen</CompilerGeneratedFilesOutputPath>
</PropertyGroup>
```

For `Post`, the generator produced:

| Member | What it does |
|---|---|
| `protected Post(DbContext context)`, `internal DbContext? _context` | EF materializes posts through this constructor and stores its context. |
| `public Blog Blog { get; internal set; }` | Loads on first read. The setter writes `BlogId` and moves the post between blogs' `Posts`. |
| `public Task<Blog> LoadBlogAsync(includes)` | Async load, with optional `Include`s on the query. |
| `internal Blog? BlogIfLoaded` | The in-memory value, never loading. |
| `public int BlogId { get; private set; }` | The foreign key. |
| `public IReadOnlyCollection<Tag> Tags { get; }` | Loads on first read. |
| `public Task<IReadOnlyCollection<Tag>> LoadTagsAsync(subQuery)` | Async load, optionally filtered. |
| `private protected bool linkTags(Tag)` | Links a post and a tag in memory; `SaveChanges` inserts the join row. |
| `private protected Task<bool> unlinkTagsAsync(Tag)` | Unlinks them, loading the pair first if needed. |

Next: the [Reference](3-reference/README.md), or [Best practices](4-best-practices.md).
