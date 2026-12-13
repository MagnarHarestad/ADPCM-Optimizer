namespace AdpcmOptimizer;

public sealed class AmigaPeriodTemplate
{
    public string Name { get; }
    public int Period { get; }
    public double SampleRateHz => 3546895.0 / Period;

    public AmigaPeriodTemplate(string name, int period)
    {
        Name = name;
        Period = period;
    }

    public override string ToString()
        => $"{Name} (period {Period}, {SampleRateHz:0.00} Hz)";
}

public static class AmigaPeriodTemplates
{
    public static readonly AmigaPeriodTemplate[] All = new AmigaPeriodTemplate[]
    {
        new AmigaPeriodTemplate("PAL 177", 177),
        new AmigaPeriodTemplate("PAL 161", 161),
        new AmigaPeriodTemplate("PAL 124", 124),
    };

    public static AmigaPeriodTemplate? FromSampleRate(int sampleRateHz)
    {
        foreach (var template in All)
        {
            if (Math.Abs(template.SampleRateHz - sampleRateHz) < 1.0)
                return template;
        }

        return null;
    }

    public static int SampleRateForPeriod(int period)
        => (int)Math.Round(3546895.0 / period, MidpointRounding.AwayFromZero);
}
