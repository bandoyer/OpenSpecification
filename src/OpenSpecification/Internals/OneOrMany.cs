using System.Diagnostics.CodeAnalysis;
using System.Threading;

namespace OpenSpecification;

internal struct OneOrMany<T> where T : class
{
    private const int DEFAULT_CAPACITY = 2;
    private object? _value;

    public readonly bool IsEmpty => _value is null;
    public readonly bool HasSingleItem => _value is T or T[] { Length: 1 };
    public readonly int Count => _value switch { null => 0, List<T> list => list.Count, _ => 1 };
    internal readonly object? RawValue => _value;
    internal static OneOrMany<T> FromRaw(object? raw) => new() { _value = raw };

    public void Add(T item)
    {
        if (_value is null)
        {
            _value = item;
            return;
        }

        if (_value is List<T> list)
        {
            list.Add(item);
            return;
        }

        if (TryGetSingle(_value, out var singleValue))
        {
            _value = new List<T>(DEFAULT_CAPACITY) { singleValue, item };
        }
    }

    public void AddSorted(T item, IComparer<T> comparer)
    {
        if (_value is null)
        {
            _value = item;
            return;
        }

        if (comparer is null)
        {
            throw new ArgumentNullException(nameof(comparer), "Comparer cannot be null.");
        }

        if (_value is List<T> list)
        {
            var index = list.FindIndex(x => comparer.Compare(item, x) < 0);
            if (index == -1)
            {
                list.Add(item);
            }
            else
            {
                list.Insert(index, item);
            }
            return;
        }

        if (TryGetSingle(_value, out var singleValue))
        {
            if (comparer.Compare(item, singleValue) < 0)
            {
                _value = new List<T>(DEFAULT_CAPACITY) { item, singleValue };
            }
            else
            {
                _value = new List<T>(DEFAULT_CAPACITY) { singleValue, item };
            }
        }
    }

    /// <summary>
    /// Gets the list value stored in the instance.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown if the value is Empty or Single.</exception>
    public readonly List<T> List
    {
        get
        {
            if (_value is List<T> list)
            {
                return list;
            }

            throw new InvalidOperationException("The value is not a list.");
        }
    }

    /// <summary>
    /// Gets the single value stored in the instance.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown if the value is Empty or Many.</exception>
    public readonly T Single
    {
        get
        {
            if (TryGetSingle(_value, out var singleValue))
            {
                return singleValue;
            }

            throw new InvalidOperationException("The value is not a single item.");
        }
    }

    /// <summary>
    /// Gets the single value stored in the instance.
    /// If the value is Empty or Many, returns null.
    /// </summary>
    public readonly T? SingleOrDefault
    {
        get
        {
            if (TryGetSingle(_value, out var singleValue))
            {
                return singleValue;
            }

            return null;
        }
    }

    public IEnumerable<T> Values => GetValues(ref _value);

    internal static IEnumerable<T> GetValues(ref object? value)
    {
        var current = Volatile.Read(ref value);
        if (current is null)
        {
            return Enumerable.Empty<T>();
        }

        if (current is List<T> list)
        {
            return list;
        }

        if (current is T[] { Length: 1 } singleArray)
        {
            return singleArray;
        }

        if (current is T singleValue)
        {
            var array = new[] { singleValue };
            var existing = Interlocked.CompareExchange(ref value, array, singleValue);
            if (ReferenceEquals(existing, singleValue))
            {
                return array;
            }

            if (existing is T[] { Length: 1 } existingArray)
            {
                return existingArray;
            }

            if (existing is List<T> existingList)
            {
                return existingList;
            }
        }

        throw new InvalidOperationException("The value is neither a single item nor a list of items.");
    }

    public readonly OneOrMany<T> Clone()
    {
        var clone = new OneOrMany<T>();

        if (TryGetSingle(_value, out var singleValue))
        {
            clone._value = singleValue;
        }
        else if (_value is List<T> list)
        {
            clone._value = list.ToList();
        }

        return clone;
    }

    private static bool TryGetSingle(object? value, [NotNullWhen(true)] out T? single)
    {
        if (value is T item)
        {
            single = item;
            return true;
        }

        if (value is T[] { Length: 1 } array)
        {
            single = array[0];
            return true;
        }

        single = null;
        return false;
    }
}
