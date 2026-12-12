using EFCore.RichDomain.Annotations;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

// B2: one-to-one. Passport is the dependent ([ForeignKey] on its reference to the owner).
// OneD: [DeleteOrphans] (ClientCascade); OneR: no attribute, so the app's Restrict convention applies.
namespace OneD
{
    [ModelEntity] public partial class Country
    {
        public Country(string name) { Name = name; }
        [Key] public int Id { get; private set; }
        public string Name { get; set; }
        [GenerateNavigation][GenerateAddRemove][InverseProperty("Country")] internal HashSet<Passport> _passports = new();
        public void RemovePassport(Passport p) => removeFromPassports(p);
    }
    [ModelEntity] public partial class Citizen
    {
        public Citizen(string name) { Name = name; }
        [Key] public int Id { get; private set; }
        public string Name { get; set; }
        [GenerateNavigation] internal Passport? _passport;
    }
    [ModelEntity] public partial class Passport
    {
        public Passport(Citizen citizen, Country country, string number) { Number = number; Country = country; Citizen = citizen; }
        [Key] public int Id { get; private set; }
        public string Number { get; set; }
        [GenerateNavigation, ForeignKey("CitizenId"), DeleteOrphans] internal Citizen _citizen = null!;
        [GenerateNavigation] internal Country _country = null!;
    }
}
namespace OneR
{
    [ModelEntity] public partial class Citizen
    {
        public Citizen(string name) { Name = name; }
        [Key] public int Id { get; private set; }
        public string Name { get; set; }
        [GenerateNavigation] internal Passport? _passport;
    }
    [ModelEntity] public partial class Passport
    {
        public Passport(Citizen citizen, string number) { Number = number; Citizen = citizen; }
        [Key] public int Id { get; private set; }
        public string Number { get; set; }
        [GenerateNavigation, ForeignKey("CitizenId")] internal Citizen _citizen = null!;
    }
}

// B2 with an optional dependent: the foreign key is nullable.
namespace OneN
{
    [ModelEntity] public partial class Citizen
    {
        public Citizen(string name) { Name = name; }
        [Key] public int Id { get; private set; }
        public string Name { get; set; }
        [GenerateNavigation] internal Passport? _passport;
    }
    [ModelEntity] public partial class Passport
    {
        public Passport(Citizen? citizen, string number) { Number = number; Citizen = citizen; }
        [Key] public int Id { get; private set; }
        public string Number { get; set; }
        [GenerateNavigation, ForeignKey("CitizenId")] internal Citizen? _citizen;
        public void Release() => Citizen = null;
    }
}
