using System;
using System.Collections.Generic;
using System.Text;
using TestModel.DataAccess;

namespace TestModel.Model;

public abstract class EntityBase
{
    public void Init(TestContext context)
    {
        _context = context;
    }

    //public abstract void OnSaved();

    protected TestContext? _context;
}
