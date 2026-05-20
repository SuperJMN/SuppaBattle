namespace SuppaBattle.Core;

public interface IRandomSource
{
    int Next(int exclusiveMax);
}

public sealed class SeededRandomSource : IRandomSource
{
    private readonly Random random;

    public SeededRandomSource(int seed)
    {
        random = new Random(seed);
    }

    public int Next(int exclusiveMax) => random.Next(exclusiveMax);
}

public sealed class SequenceRandomSource : IRandomSource
{
    private readonly Queue<int> values;

    public SequenceRandomSource(IEnumerable<int> values)
    {
        this.values = new Queue<int>(values);
    }

    public int Next(int exclusiveMax)
    {
        if (values.Count == 0)
        {
            return 0;
        }

        return Math.Clamp(values.Dequeue(), 0, Math.Max(0, exclusiveMax - 1));
    }
}
