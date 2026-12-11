namespace Wema.Onboarding.Domain.Locations;

/// <summary>A Local Government Area. Every LGA belongs to exactly one state.</summary>
public sealed class Lga
{
    private Lga()
    {
    }

    public Lga(int id, string name, int stateId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        Id = id;
        Name = name;
        StateId = stateId;
    }

    public int Id { get; private set; }

    public string Name { get; private set; } = null!;

    public int StateId { get; private set; }

    public State? State { get; private set; }
}
