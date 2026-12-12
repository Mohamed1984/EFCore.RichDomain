using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Internal;
using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Text;

namespace TestModel
{
    public interface IRef<T> where T : class
    {
        public Task<T> LoadAsync();
    }
    public class ValueRef<T> : IRef<T> where T : class
    {
        public ValueRef(T value)
        {
            _value = value;
        }
        private T _value;

        public async Task<T> LoadAsync()
        {
            return _value;
        }
        //private DbContext _context;
    }

    public class DbRef<Parent, Child> where Child : class where Parent : class
    {
        private readonly DbContext _context;
        private readonly Parent _parentEntity;
        private readonly Expression<Func<Parent, Child?>> _navigationSelector;
        private Child? _value;

        public DbRef(DbContext context, Parent parentEntity, Expression<Func<Parent, Child?>> navigationSelector)
        {
            _context = context;
            _parentEntity = parentEntity;
            _navigationSelector = navigationSelector;
        }

        public async Task<Child> LoadAsync()
        {
            if (_value == null)
            {
                // Use Reference() for a single navigation property
                var referenceEntry = _context.Entry(_parentEntity).Reference(_navigationSelector);

                await referenceEntry.LoadAsync();
                _value = referenceEntry.CurrentValue;
            }

            return _value!;
        }
    }
}
