using System;

internal readonly record struct RacerTraits(float Accuracy, float Aggression, float Reaction)
{
    private static readonly float[] Top = [.84f, .76f, .82f];
    private static readonly float[] BelowTop = [.83f, .75f, .81f];

    internal static RacerTraits Create(Random random)
    {
        float[] values = [.6f + random.NextSingle() * .32f, .25f + random.NextSingle() * .7f, .5f + random.NextSingle() * .45f];
        int best = 0;
        for (int i = 1; i < values.Length; i++)
            if (Score(i) > Score(best)) best = i;
        for (int i = 0; i < values.Length; i++)
            if (i != best && values[i] >= Top[i]) values[i] = BelowTop[i];
        return new RacerTraits(values[0], values[1], values[2]);

        float Score(int i) => (values[i] - Top[i]) / (1 - Top[i]);
    }

    internal string Description =>
        (Accuracy < .7f ? "Нервный" : Accuracy < Top[0] ? "Точный" : "Ювелир") + " · " +
        (Aggression < .48f ? "Осторожный" : Aggression < Top[1] ? "Напористый" : "Жёсткий") + " · " +
        (Reaction < .65f ? "Задумчивый" : Reaction < Top[2] ? "Быстрый" : "Молния");
}
