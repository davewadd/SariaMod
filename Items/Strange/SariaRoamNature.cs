namespace SariaMod.Items.Strange
{
    /// <summary>
    /// Her temperament in free roam. Everything that makes her move like a healthy, a badly wounded or a cursed Saria
    /// is a number in this file, so a new state is a new line here and nothing else.
    /// </summary>
    internal sealed record SariaRoamNature
    {
        /// <summary>Part of her owner's running speed she reaches.</summary>
        internal float Speed { get; init; } = 1f;
        /// <summary>Jumps in a row, three is what the Link Cable allows. 0 = she only walks.</summary>
        internal int Jumps { get; init; } = 3;
        internal bool Flies { get; init; } = true;
        /// <summary>How close an enemy may come, in tiles, before she makes room. 0 = she does not care.</summary>
        internal float Caution { get; init; } = 8f;
        /// <summary>How much she wants to look at things and places. 0 = not at all.</summary>
        internal float Curiosity { get; init; } = 1f;
        /// <summary>Tiles she likes to keep from her owner while both stand still.</summary>
        internal float Company { get; init; } = 3.5f;
        /// <summary>How fast moving tires her. At 1 a long run is fine.</summary>
        internal float Tires { get; init; } = 1f;
        /// <summary>Runs faster than she normally can to catch up with her owner.</summary>
        internal bool Rushes { get; init; } = true;
        /// <summary>Hops on a long run, smiles at animals.</summary>
        internal bool Playful { get; init; } = true;

        internal static readonly SariaRoamNature Healthy = new SariaRoamNature();

        /// <summary>She can only walk, and slowly. Stops to catch her breath and keeps well away from enemies.</summary>
        internal static readonly SariaRoamNature Wounded = new SariaRoamNature
        {
            Speed = 0.42f, Jumps = 0, Flies = false, Caution = 14f, Curiosity = 0f, Company = 2.5f, Tires = 7f, Rushes = false, Playful = false,
        };

        /// <summary>Walks up to her owner without a pause, whatever is in between. Nothing can hurt her, so nothing makes her step aside.</summary>
        internal static readonly SariaRoamNature CursedForm = new SariaRoamNature
        {
            Speed = 0.6f, Jumps = 0, Flies = false, Caution = 0f, Curiosity = 0f, Company = 0f, Tires = 0f, Rushes = false, Playful = false,
        };
    }
}
