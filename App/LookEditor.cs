namespace IdlePocket;

internal enum FaceMode { Original, One, Several }

// One row of faces on the timeline.
internal sealed class Lane(string title, FaceTrack track, FaceTrack original)
{
    internal readonly string Title = title;
    internal readonly PlayClock Clock = new();
    internal FaceTrack Track = track, Original = original;
    // The selected face, or a spot for a new one. Without either, a face goes on the rest of the time.
    internal int Picked = -1;
    internal int? Spot;
}

// A look while it is being made. Nothing is written until it is saved.
internal sealed class LookEditor
{
    internal readonly LookBook Book;
    internal readonly Variant Variant;
    // The look being changed, or null for a new one.
    internal readonly string? Key;
    internal readonly Lane? Loop, Intro;
    internal string Name = "", Note = "";
    internal bool Named;
    internal FaceMode Mode;
    internal string One = "";
    internal bool SkipIntro;
    // The joints this look puts back in place.
    internal readonly HashSet<string> Fixes = [];
    internal IntroChoice? Start;
    internal Lane? Current;
    readonly string opened;
    readonly int fixesFrom;

    internal bool CanFace => Book.Problem == null;
    internal bool CanTime => CanFace && Loop != null;

    internal LookEditor(LookBook book, Variant variant, string? key)
    {
        (Book, Variant, Key) = (book, variant, key);
        var look = book.Looks.Find(l => l.Key == key);
        Start = book.Intros.FirstOrDefault();
        if (book.Timing is { } timing) Loop = new(book.Slot.Loops ? "Loop" : "Emote", look?.Faces ?? timing.Original, timing.Original);
        if (look?.Intro is { } worn)
        {
            if (book.Intros.Find(i => i.Source == worn.Source) is { } from) Start = from;
            else if (book.Slot.PlaysIntro) Note = "The intro of this look is gone from the mod. Saving goes back to the current one.";
        }
        if (Start != null) Intro = new("Intro", look?.Intro is { } w && w.Source == Start.Source ? w with { Off = false } : Start.Original, Start.Original);
        Current = Loop;
        // A new look starts with the fixes of the one in use.
        Fixes.UnionWith((look ?? (key == null ? book.Looks.Find(l => l.Key == book.Active) : null))?.Fixes ?? []);
        fixesFrom = key == null ? Fixes.Count : 0;
        SkipIntro = look?.Intro is { Off: true } && Intro != null;
        if (look != null)
        {
            Name = look.Name;
            if (look.Broken) Note = "This look could not be read. Saving replaces it.";
        }
        bool plain = look?.Faces is { Blocks.Length: 0 };
        // An intro that wears the same face, or was never touched, still counts as one face.
        bool even = Intro == null || Intro.Track.Recipe == Intro.Original.Recipe || Intro.Track is { Blocks.Length: 0 } t && t.Base == look?.Faces?.Base;
        One = plain ? look!.Faces!.Base : "";
        Mode = !CanFace ? FaceMode.Original
            : look == null ? FaceMode.One
            : plain && even ? FaceMode.One
            : look.Faces == null && (Intro == null || SkipIntro || Intro.Track.Recipe == Intro.Original.Recipe) ? FaceMode.Original
            : CanTime ? FaceMode.Several : FaceMode.Original;
        // A name that came from the choices keeps following them.
        Named = look != null && !IsDefault(look.Name);
        if (Name == "") Name = Suggest();
        opened = State();
    }

    // Switching keeps what was chosen so far.
    internal void Use(FaceMode mode)
    {
        if (mode == Mode || !CanFace || mode == FaceMode.Several && !CanTime) return;
        if (mode == FaceMode.Several && One != "" && Loop!.Track is { Blocks.Length: 0 })
        {
            Loop.Track = Loop.Track with { Base = One };
            if (Intro != null) Intro.Track = Intro.Track with { Base = One, Blocks = [] };
        }
        if (mode == FaceMode.One && One == "" && Loop?.Track is { Base: not "" } t && t.Recipe != Loop.Original.Recipe) One = t.Base;
        Mode = mode;
        Rename();
    }

    // A click on a face goes to whatever is selected.
    internal void Wear(string face)
    {
        Note = "";
        if (Mode != FaceMode.Several) { Mode = FaceMode.One; One = face; Rename(); return; }
        var lane = Current!;
        if (lane.Picked >= 0 && lane.Picked < lane.Track.Blocks.Length) lane.Track = lane.Track.Wear(lane.Picked, face);
        else if (lane.Spot is { } at)
        {
            if (lane.Track.Add(face, at) is { } added)
            {
                lane.Track = added;
                lane.Picked = added.Blocks.Length - 1;
                lane.Spot = null;
            }
            else Note = "There is no room at that spot. Pick an empty one or shorten a face.";
        }
        else lane.Track = lane.Track with { Base = face };
        Rename();
    }

    // The face shown as chosen for the current selection.
    internal string Worn => Mode switch
    {
        FaceMode.One => One,
        FaceMode.Several when Current is { } lane => lane.Picked >= 0 && lane.Picked < lane.Track.Blocks.Length ? lane.Track.Blocks[lane.Picked].Face : lane.Spot != null ? "" : lane.Track.Base,
        _ => ""
    };

    internal void Remove(Lane lane)
    {
        if (lane.Picked < 0 || lane.Picked >= lane.Track.Blocks.Length) return;
        lane.Track = lane.Track.Remove(lane.Picked);
        lane.Picked = -1;
        Rename();
    }

    internal void Pick(IntroChoice start)
    {
        if (Intro == null || start == Start) return;
        // Keep edited faces when they fit the other intro.
        var next = Intro.Track.Recipe == Intro.Original.Recipe ? start.Original : Intro.Track.Resize(start.Original.Length) is { } fit ? fit with { Source = start.Source } : start.Original;
        (Intro.Track, Intro.Original, Intro.Picked, Intro.Spot, Start) = (next, start.Original, -1, null, start);
    }

    internal bool Resize(int length)
    {
        if (Loop!.Track.Resize(length) is not { } next) { Note = "Move or remove the faces past that point first."; return false; }
        (Loop.Track, Note) = (next, "");
        if (Loop.Spot >= length) Loop.Spot = null;
        return true;
    }

    internal LookDraft Draft
    {
        get
        {
            FaceTrack? faces = null, intro = null;
            if (Mode == FaceMode.One && One != "")
            {
                faces = new(Book.Timing?.Frames ?? 60, true, One, []);
                if (Intro != null) intro = Intro.Original with { Base = One, Blocks = [] };
            }
            if (Mode == FaceMode.Several)
            {
                if (Loop!.Track.Recipe != Loop.Original.Recipe) faces = Loop.Track;
                intro = Intro?.Track;
            }
            if (Intro != null)
            {
                intro ??= Start != Book.Intros[0] || SkipIntro ? Intro.Original : null;
                if (SkipIntro) intro = intro! with { Off = true };
            }
            return new(Name.Trim(), faces, intro, Book.Faults.Select(f => f.Joint.Key).Where(Fixes.Contains).ToArray());
        }
    }

    string State()
    {
        var d = Draft;
        return $"{(Key == null && !Named ? "" : d.Name)}\n{d.Faces?.Recipe}\n{d.Intro?.Recipe}\n{string.Join(' ', d.Fixes)}";
    }
    internal bool Changed => State() != opened;

    internal string? Issue
    {
        get
        {
            var d = Draft;
            if (d.Faces is { Valid: false } || d.Intro is { Valid: false }) return "Choose a face for the rest of the time.";
            if (d.Faces == null && d.Fixes.Length <= fixesFrom && Book.KeepsIntro(d.Intro, Key)) return Mode == FaceMode.Original ? "Pick a change first." : "Pick a face first.";
            if (Key != null && !Changed) return "Nothing changed yet.";
            return Book.NameIssue(Name, Key);
        }
    }

    // The name that fits the choices.
    string Default()
    {
        var parts = new List<string>();
        if (Mode == FaceMode.One && One != "") parts.Add(Faces.Label(One));
        if (Mode == FaceMode.Several)
        {
            var faces = Loop!.Track.Blocks.OrderBy(b => b.Start).Select(b => b.Face).Prepend(Loop.Track.Base).Where(f => f != "").Distinct().Select(Faces.Label).ToArray();
            parts.Add(faces.Length is > 0 and <= 2 ? string.Join(" & ", faces) : "Mixed faces");
        }
        if (SkipIntro) parts.Add("no intro");
        if (Fixes.Count > 0) parts.Add("fixed bones");
        if (parts.Count == 0) return "My look";
        string name = string.Join(", ", parts);
        return char.ToUpperInvariant(name[0]) + name[1..];
    }
    string Suggest() => Book.FreeName(Default(), Key);

    // Version 1 called every timeline "Timeline" with a number.
    bool IsDefault(string name)
    {
        string plain = name.TrimEnd("0123456789".ToCharArray()).TrimEnd();
        return name == Default() || plain == Default() || plain is "Timeline" or "My look";
    }

    internal void Toggle(Joint joint)
    {
        if (!Fixes.Remove(joint.Key)) Fixes.Add(joint.Key);
        Rename();
    }

    // Starts with every broken joint put back and nothing else.
    internal void Mend()
    {
        if (One == "") Use(FaceMode.Original);
        Fixes.UnionWith(Book.Wrong.Where(f => f.Fixable).Select(f => f.Joint.Key));
        Rename();
    }

    // The name follows the choices until the player types one.
    internal void Rename() { if (!Named) Name = Suggest(); }
    internal bool CanReset => Name.Trim() != Suggest();
    internal void ResetName() { Named = false; Rename(); }
}
