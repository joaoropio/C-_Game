using System;

class Flask<T>
{
    private T? item;

    public bool IsEmpty { get; private set; } = true;

    public void Put(T value)
    {
        item = value;
        IsEmpty = false;
    }

    public T Take()
    {
        if (IsEmpty)
        {
            throw new InvalidOperationException("The flask is empty.");
        }

        IsEmpty = true;
        return item!;
    }
}

static class Shelf
{
    public static T Larger<T>(T a, T b) where T : IComparable<T>
    {
        return a.CompareTo(b) >= 0 ? a : b;
    }
}
