using EFCore.RichDomain.Annotations;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

// B4: a key found by EF's convention {Type}Id, without [Key].
namespace Conv
{
    [ModelEntity] public partial class Book
    {
        public Book(string title) { Title = title; }
        public int BookId { get; private set; }
        public string Title { get; set; }
        [GenerateNavigation][InverseProperty("Book")] internal HashSet<Review> _reviews = new();
    }
    [ModelEntity] public partial class Review
    {
        public Review(Book b) { Book = b; }
        [Key] public int Id { get; private set; }
        [GenerateNavigation] internal Book _book = null!;
        public void MoveTo(Book b) => Book = b;
    }
}

// B5: an owned reference gets no foreign-key planning and no diagnostic.
namespace Own
{
    [Owned] public class Address { public string City { get; set; } = ""; }
    [ModelEntity] public partial class Customer
    {
        private Customer() { }
        public Customer(Address a) { Address = a; }
        [Key] public int Id { get; private set; }
        [GenerateNavigation] internal Address _address = null!;
        public void Relocate(Address a) => Address = a;
    }
}
