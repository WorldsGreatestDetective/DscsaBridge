namespace DscsaBridge.X12;

/// <summary>Thrown when text cannot be read as an X12 interchange at all.</summary>
public sealed class X12FormatException(string message) : Exception(message);

/// <summary>The separator characters an interchange declares in its ISA segment.</summary>
public sealed record X12Delimiters(char Element, char Component, char Segment, char? Repetition);

/// <summary>A problem found while checking the envelope structure, with the X12 syntax error code where one exists.</summary>
/// <param name="Code">For transaction-level errors, the AK5 code used in a 997 (e.g. "4" = segment count mismatch).</param>
/// <param name="Message">A human-readable description.</param>
public sealed record X12Error(string Code, string Message);

/// <summary>
/// One segment, e.g. <c>IT1*1*3*EA*45.00**N4*99999010101</c>.
/// Elements are numbered the way X12 implementation guides number them: <c>segment[1]</c> is IT101.
/// </summary>
public sealed class X12Segment
{
    private readonly string[] _parts;

    public X12Segment(string[] parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        if (parts.Length == 0 || parts[0].Length == 0)
        {
            throw new ArgumentException("A segment needs an identifier.", nameof(parts));
        }

        _parts = parts;
    }

    /// <summary>The segment identifier, e.g. "IT1".</summary>
    public string Id => _parts[0];

    /// <summary>The number of data elements after the identifier.</summary>
    public int ElementCount => _parts.Length - 1;

    /// <summary>The element at an X12 position (1-based). Missing elements return an empty string.</summary>
    public string this[int position] => position > 0 && position < _parts.Length ? _parts[position] : string.Empty;

    public string ToString(char elementSeparator) => string.Join(elementSeparator, _parts);

    public override string ToString() => ToString('*');
}

/// <summary>An ST/SE transaction set, such as one invoice (810) or one ship notice (856).</summary>
public sealed class X12Transaction
{
    public required X12Segment St { get; init; }

    public X12Segment? Se { get; init; }

    /// <summary>The segments between ST and SE.</summary>
    public required IReadOnlyList<X12Segment> Segments { get; init; }

    public required IReadOnlyList<X12Error> Errors { get; init; }

    /// <summary>The transaction set identifier, e.g. "810".</summary>
    public string TransactionSetId => St[1];

    public string ControlNumber => St[2];

    public bool IsValid => Errors.Count == 0;
}

/// <summary>A GS/GE functional group of transactions of the same kind.</summary>
public sealed class X12FunctionalGroup
{
    public required X12Segment Gs { get; init; }

    public X12Segment? Ge { get; init; }

    public required IReadOnlyList<X12Transaction> Transactions { get; init; }

    /// <summary>The functional identifier code, e.g. IN for invoices or SH for ship notices.</summary>
    public string FunctionalIdCode => Gs[1];

    public string ControlNumber => Gs[6];

    public string Version => Gs[8];
}

/// <summary>An ISA/IEA interchange: the outer envelope of an X12 file.</summary>
public sealed class X12Interchange
{
    public required X12Delimiters Delimiters { get; init; }

    public required X12Segment Isa { get; init; }

    public X12Segment? Iea { get; init; }

    public required IReadOnlyList<X12FunctionalGroup> Groups { get; init; }

    /// <summary>Envelope problems: control numbers, counts, missing trailers.</summary>
    public required IReadOnlyList<X12Error> Errors { get; init; }

    public string SenderQualifier => Isa[5];

    public string SenderId => Isa[6].Trim();

    public string ReceiverQualifier => Isa[7];

    public string ReceiverId => Isa[8].Trim();

    public string ControlNumber => Isa[13];

    public bool IsTest => Isa[15] == "T";

    public IEnumerable<X12Transaction> Transactions => Groups.SelectMany(g => g.Transactions);

    /// <summary>True when the envelope and every transaction passed the structural checks.</summary>
    public bool IsValid => Errors.Count == 0 && Transactions.All(t => t.IsValid);
}
