using EFCore.RichDomain.Annotations;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

// The clean model (no case defined) must build with no DDD diagnostic.
namespace Clean
{
    [Owned] public class Address { public string City { get; set; } = ""; }
    [ModelEntity] public partial class Customer
    {
        [Key] public int Id { get; private set; }
        [GenerateNavigation] internal Address _address = null!;                            // B5: no DDD007
    }
    [ModelEntity] public partial class Book
    {
        public int BookId { get; private set; }                                             // B4: no DDD007
        [GenerateNavigation][InverseProperty("Book")] internal HashSet<Review> _reviews = new();
    }
    [ModelEntity] public partial class Review
    {
        [Key] public int Id { get; private set; }
        [GenerateNavigation] internal Book _book = null!;
    }
    [ModelEntity] public partial class Citizen
    {
        [Key] public int Id { get; private set; }
        [GenerateNavigation] internal Passport? _passport;
#if CASE_DDD006_ONE_TO_ONE
        public void Detach() => _passport = null;                                          // DDD006
#endif
    }
    [ModelEntity] public partial class Passport
    {
        [Key] public int Id { get; private set; }
        [GenerateNavigation, ForeignKey("CitizenId"), DeleteOrphans] internal Citizen _citizen = null!;
    }
    [ModelEntity] public partial class Vet
    {
        [Key] public int Id { get; private set; }
        [GenerateNavigation][InverseProperty("Vet")] internal HashSet<Dog> _dogs = new();
        [GenerateNavigation][InverseProperty("Vet")] internal HashSet<Cat> _cats = new();
    }
    [ModelEntity] public abstract partial class Pet
    {
        [Key] public int Id { get; private set; }
        [GenerateNavigation] internal Vet? _vet;
#if CASE_DDD006_FK
        public void Hack() => _vetId = 5;                                                   // DDD006
#endif
    }
    [ModelEntity] public partial class Dog : Pet
    {
#if CASE_DDD006_HOOK
        public void Hack(Vet v) => OnVetChanged(null, v);                                  // DDD006
#endif
    }
    [ModelEntity] public partial class Cat : Pet { }
}

#if CASE_DDD007
namespace D7
{
    [ModelEntity] public partial class Tag { public string Label { get; set; } = ""; }   // no key property: shadow key
    [ModelEntity] public partial class Note
    {
        [Key] public int Id { get; private set; }
        [GenerateNavigation] internal Tag? _tag;                                            // DDD007
    }
}
#endif

#if CASE_DDD008_NEITHER || CASE_DDD008_BOTH
namespace D8
{
    [ModelEntity] public partial class Owner
    {
        [Key] public int Id { get; private set; }
#if CASE_DDD008_BOTH
        [ForeignKey("CarId")]
#endif
        [GenerateNavigation] internal Car? _car;                                            // DDD008
    }
    [ModelEntity] public partial class Car
    {
        [Key] public int Id { get; private set; }
#if CASE_DDD008_BOTH
        [ForeignKey("OwnerId")]
#endif
        [GenerateNavigation] internal Owner _owner = null!;                                 // DDD008
    }
}
#endif

#if CASE_DDD009
namespace D9
{
    [ModelEntity] public partial class Currency
    {
        [Key] public int Id { get; private set; }
        public string Code { get; set; } = "";
    }
    [ModelEntity] public partial class Price
    {
        [Key] public int Id { get; private set; }
        [GenerateNavigation, ForeignKey("CurrencyCode")] internal Currency _currency = null!;   // DDD009
    }
}
#endif

#if CASE_DDD010
namespace D10
{
    [ModelEntity] public partial class Department
    {
        [Key] public int Id { get; private set; }
        [GenerateNavigation][InverseProperty("Department")] internal HashSet<Employee> _employees = new();
    }
    [ModelEntity] public partial class Employee
    {
        [Key] public int Id { get; private set; }
        [GenerateNavigation, DeleteOrphans] internal Department _department = null!;       // DDD010: a many-to-one
    }
}
#endif
