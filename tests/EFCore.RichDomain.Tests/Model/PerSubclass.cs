using EFCore.RichDomain.Annotations;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

// B1: a base reference whose inverse collections are typed per subclass (Pet.Vet <-> Vet.Dogs / Vet.Cats).
// Mapped as TPH, TPT or TPC by the test's context.
namespace Inh
{
    [ModelEntity] public partial class Person
    {
        public Person(string name) { Name = name; }
        [Key] public int Id { get; private set; }
        public string Name { get; set; }
        [GenerateNavigation][InverseProperty("Owner")] internal HashSet<Pet> _pets = new();
    }
    [ModelEntity] public partial class Vet
    {
        public Vet(string name) { Name = name; }
        [Key] public int Id { get; private set; }
        public string Name { get; set; }
        [GenerateNavigation][InverseProperty("Vet")] internal HashSet<Dog> _dogs = new();
        [GenerateNavigation][InverseProperty("Vet")] internal HashSet<Cat> _cats = new();
    }
    [ModelEntity] public abstract partial class Pet
    {
        protected Pet(int id, Person owner) { Id = id; Owner = owner; }
        [Key] public int Id { get; private set; }
        [GenerateNavigation] internal Person _owner = null!;
        [GenerateNavigation] internal Vet? _vet;
        public void MoveTo(Person p) => Owner = p;
        public void AssignVet(Vet? v) => Vet = v;
    }
    [ModelEntity] public partial class Dog : Pet
    {
        public Dog(int id, Person owner) : base(id, owner) { }
        public bool Barks { get; set; }
    }
    [ModelEntity] public partial class Cat : Pet
    {
        public Cat(int id, Person owner) : base(id, owner) { }
        public int Lives { get; set; } = 9;
    }
}

// B1 in the app's shape: the base is not an EF entity; each subclass is a root with its own table.
namespace Unmapped
{
    [ModelEntity] public partial class Stable
    {
        public Stable(string name) { Name = name; }
        [Key] public int Id { get; private set; }
        public string Name { get; set; }
        [GenerateNavigation][InverseProperty("Stable")] internal HashSet<Horse> _horses = new();
        [GenerateNavigation][InverseProperty("Stable")] internal HashSet<Pony> _ponies = new();
    }
    [ModelEntity] public abstract partial class Animal
    {
        protected Animal() { }
        [Key] public int Id { get; private set; }
        [GenerateNavigation] internal Stable? _stable;
        public void Keep(Stable? s) => Stable = s;
    }
    [ModelEntity][Table("Horses")] public partial class Horse : Animal { public Horse() { } }
    [ModelEntity][Table("Ponies")] public partial class Pony : Animal { public Pony() { } }
}
