using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Lumina;
class InspectAssets
{
    static void Main(string[] args)
    {
        var asm = typeof(GameData).Assembly;
        foreach (var t in asm.GetTypes().Where(t => args.Any(a => t.FullName.Contains(a))))
        {
            Console.WriteLine("TYPE " + t.FullName);
            foreach(var x in t.GetConstructors()) Console.WriteLine("  CTOR " + x);
            foreach(var x in t.GetProperties(BindingFlags.Public|BindingFlags.Instance|BindingFlags.DeclaredOnly)) Console.WriteLine("  PROP " + x);
            foreach(var x in t.GetFields(BindingFlags.Public|BindingFlags.Instance|BindingFlags.DeclaredOnly)) Console.WriteLine("  FIELD " + x.FieldType + " " + x.Name);
            foreach(var x in t.GetMethods(BindingFlags.Public|BindingFlags.Instance|BindingFlags.DeclaredOnly).Where(x=>!x.IsSpecialName)) Console.WriteLine("  METHOD " + x);
        }
    }
}
