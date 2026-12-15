namespace Commandeer.Cmd.Attach;

/// <summary>
/// The C# name of a type without its namespace, as an app writes it in <c>MapAttach&lt;T&gt;()</c>, for the startup
/// messages of a bad declaration: <see cref="AttachMap.Create"/>'s in a console app and <c>Commandeer.Asp</c>'s host
/// mappings (F20, F23). Type arguments keep their type names (<c>Int32</c>, not <c>int</c>).
/// </summary>
internal static class CSharpName
{
    /// <summary>
    /// Names <paramref name="type"/>: <c>CountQuery</c>, <c>Page&lt;Order&gt;</c> for a generic type,
    /// <c>Outer.Inner</c> for a nested type, <c>Outer&lt;Order&gt;.Inner</c> for a nested type of a generic type, and an
    /// array, pointer or by-ref type as its element's name with <c>[]</c> (<c>[,]</c> and so on by rank), <c>*</c> or
    /// <c>&amp;</c>.
    /// </summary>
    /// <param name="type">Any type, usually a mapped request type.</param>
    /// <returns>The name.</returns>
    public static string Of(Type type)
    {
        if (type.IsGenericParameter)
            return type.Name;

        // an array, pointer or by-ref type has no declaring type of its own: its element has
        if (type.HasElementType)
        {
            var element = Of(type.GetElementType()!);
            if (type.IsArray)
                return $"{element}[{new string(',', type.GetArrayRank() - 1)}]";
            return element + (type.IsPointer ? "*" : "&");
        }

        // a constructed type holds the arguments of every level, the outermost first; each level of its definition
        // takes as many as it declares beyond its declaring type's (a nested type of a generic type has no backtick)
        var arguments = type.GetGenericArguments();
        var levels = new List<string>();
        for (Type? level = type.IsConstructedGenericType ? type.GetGenericTypeDefinition() : type;
             level is not null;
             level = level.DeclaringType)
        {
            var outer = level.DeclaringType is { } declaring ? Arity(declaring) : 0;
            var own = Arity(level);
            var tick = level.Name.IndexOf('`');
            var name = tick < 0 ? level.Name : level.Name[..tick];
            levels.Add(own > outer ? $"{name}<{string.Join(", ", arguments[outer..own].Select(Of))}>" : name);
        }

        levels.Reverse();
        return string.Join(".", levels);
    }

    /// <summary>How many generic parameters <paramref name="type"/> has, its declaring types' included.</summary>
    /// <param name="type">A type definition.</param>
    /// <returns>The count; 0 for a type that is not generic.</returns>
    private static int Arity(Type type) => type.IsGenericType ? type.GetGenericArguments().Length : 0;
}
