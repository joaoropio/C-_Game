class Bell
{
    public event Action<int>? Rang;

    public void Ring(int times)
    {
        Rang?.Invoke(times);
    }
}
