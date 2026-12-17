delegate int Brew(int power);

static class Cauldron
{
    public static int Double(int p)
    {
        return p * 2;
    }

    public static int AddOne(int p)
    {
        return p + 1;
    }

    public static int ApplyTwice(Brew brew, int power)
    {
        return brew(brew(power));
    }
}
