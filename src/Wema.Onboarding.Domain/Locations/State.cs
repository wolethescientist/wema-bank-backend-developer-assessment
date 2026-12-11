namespace Wema.Onboarding.Domain.Locations;

/// <summary>A Nigerian state (or the Federal Capital Territory). Reference data, seeded once.</summary>
public sealed class State
{
    private readonly List<Lga> _lgas = [];

    private State()
    {
    }

    public State(int id, string name, string code)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(code);

        Id = id;
        Name = name;
        Code = code;
    }

    public int Id { get; private set; }

    public string Name { get; private set; } = null!;

    /// <summary>Two-letter state code, e.g. <c>LA</c> for Lagos.</summary>
    public string Code { get; private set; } = null!;

    public IReadOnlyCollection<Lga> Lgas => _lgas;
}
