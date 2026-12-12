# 3. Reference

- [Annotations](annotations.md): the generator's attributes, the EF attributes it reads, and the members each produces.
- Relationship behavior:
  - [Many-to-one and one-to-many](many-to-one.md)
  - [Many-to-many](many-to-many.md)
  - [One-to-one](one-to-one.md)
- [Inheritance: TPH, TPT, TPC](inheritance.md), including base-class references paired with a different collection in each subclass.
- [Design patterns](design-patterns.md) that the generated code implements, and how to use them.
- [Diagnostics](diagnostics.md): DDD001–DDD010, with causes and fixes.

## Naming conventions used throughout

For a field `_department` (any leading underscores removed, first letter upper-cased):

| Generated member | Name |
|---|---|
| Navigation property | `Department` |
| Async loader | `LoadDepartmentAsync` |
| Loaded flag | `_isDepartmentLoaded` |
| In-memory accessor (references) | `DepartmentIfLoaded` |
| Foreign-key property (references) | `DepartmentId`, or the names in `[ForeignKey]` |
| Add/remove (one-to-many collections) | `addToCourses`, `removeFromCourses` |
| Link/unlink (many-to-many collections) | `linkTags`, `unlinkTagsAsync` |
| Per-subclass hook (references) | `OnDepartmentChanged` |
