using System.Globalization;

namespace DscsaBridge.X12;

/// <summary>
/// Reads an X12 interchange and checks its envelopes the way a trading partner's translator would:
/// segment counts, control numbers and trailers. It does not throw for envelope problems; it records
/// them in <see cref="X12Interchange.Errors"/> and <see cref="X12Transaction.Errors"/> so a 997 can report them.
/// </summary>
public static class X12Parser
{
    /// <summary>The ISA segment is fixed-width: 106 characters including its terminator.</summary>
    private const int IsaLength = 106;

    public static X12Interchange Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var start = text.IndexOf("ISA", StringComparison.Ordinal);
        if (start < 0)
        {
            throw new X12FormatException("No ISA segment found, so this is not an X12 interchange.");
        }

        text = text[start..];
        if (text.Length < IsaLength)
        {
            throw new X12FormatException($"The ISA segment must be {IsaLength} characters long; the file is shorter than that.");
        }

        // The ISA segment declares its own delimiters by position.
        var elementSeparator = text[3];
        var componentSeparator = text[104];
        var segmentTerminator = text[105];

        var segments = new List<X12Segment>();
        foreach (var raw in text.Split(segmentTerminator))
        {
            var trimmed = raw.Trim(); // tolerate line breaks after each terminator
            if (trimmed.Length > 0)
            {
                segments.Add(new X12Segment(trimmed.Split(elementSeparator)));
            }
        }

        var isa = segments[0];
        var errors = new List<X12Error>();
        if (isa.ElementCount != 16)
        {
            errors.Add(new X12Error("", $"ISA should have 16 elements but has {isa.ElementCount}; check the delimiters."));
        }

        char? repetition = string.CompareOrdinal(isa[12], "00501") >= 0 && isa[11].Length == 1 ? isa[11][0] : null;
        var delimiters = new X12Delimiters(elementSeparator, componentSeparator, segmentTerminator, repetition);

        var groups = new List<X12FunctionalGroup>();
        X12Segment? iea = null;

        X12Segment? gs = null;
        List<X12Transaction>? transactions = null;
        X12Segment? st = null;
        List<X12Segment>? body = null;

        void CloseTransaction(X12Segment? se)
        {
            var header = st!;
            var content = body!;
            var txErrors = new List<X12Error>();
            if (se is null)
            {
                txErrors.Add(new X12Error("2", $"Transaction set {header[2]} has no SE trailer."));
            }
            else
            {
                if (se[2] != header[2])
                {
                    txErrors.Add(new X12Error("3", $"SE02 control number '{se[2]}' does not match ST02 '{header[2]}'."));
                }

                var actual = content.Count + 2; // ST and SE are included in the count
                if (!int.TryParse(se[1], NumberStyles.None, CultureInfo.InvariantCulture, out var declared) || declared != actual)
                {
                    txErrors.Add(new X12Error("4", $"SE01 says {se[1]} segments but transaction set {header[2]} has {actual}."));
                }
            }

            var transaction = new X12Transaction { St = header, Se = se, Segments = content, Errors = txErrors };
            if (transactions is null)
            {
                errors.Add(new X12Error("", $"Transaction set {header[2]} is not inside a GS/GE functional group and was skipped."));
            }
            else
            {
                transactions.Add(transaction);
            }

            st = null;
            body = null;
        }

        void CloseGroup(X12Segment? ge)
        {
            if (st is not null)
            {
                CloseTransaction(null);
            }

            var header = gs!;
            var members = transactions!;
            if (ge is null)
            {
                errors.Add(new X12Error("", $"Functional group {header[6]} has no GE trailer."));
            }
            else
            {
                if (ge[2] != header[6])
                {
                    errors.Add(new X12Error("", $"GE02 control number '{ge[2]}' does not match GS06 '{header[6]}'."));
                }

                if (ge[1] != members.Count.ToString(CultureInfo.InvariantCulture))
                {
                    errors.Add(new X12Error("", $"GE01 says {ge[1]} transaction sets but group {header[6]} has {members.Count}."));
                }
            }

            groups.Add(new X12FunctionalGroup { Gs = header, Ge = ge, Transactions = members });
            gs = null;
            transactions = null;
        }

        for (var i = 1; i < segments.Count; i++)
        {
            var segment = segments[i];
            switch (segment.Id)
            {
                case "ISA":
                    errors.Add(new X12Error("", "The file contains more than one interchange; only the first was read."));
                    i = segments.Count; // stop
                    break;

                case "GS":
                    if (gs is not null)
                    {
                        CloseGroup(null);
                    }

                    gs = segment;
                    transactions = [];
                    break;

                case "ST":
                    if (st is not null)
                    {
                        CloseTransaction(null);
                    }

                    st = segment;
                    body = [];
                    break;

                case "SE":
                    if (st is null)
                    {
                        errors.Add(new X12Error("", "Found an SE segment with no matching ST."));
                    }
                    else
                    {
                        CloseTransaction(segment);
                    }

                    break;

                case "GE":
                    if (gs is null)
                    {
                        errors.Add(new X12Error("", "Found a GE segment with no matching GS."));
                    }
                    else
                    {
                        CloseGroup(segment);
                    }

                    break;

                case "IEA":
                    iea = segment;
                    i = segments.Count; // anything after IEA is ignored
                    break;

                default:
                    if (st is null)
                    {
                        errors.Add(new X12Error("", $"Segment {segment.Id} is outside a transaction set and was ignored."));
                    }
                    else
                    {
                        body!.Add(segment);
                    }

                    break;
            }
        }

        if (gs is not null)
        {
            CloseGroup(null);
        }

        if (iea is null)
        {
            errors.Add(new X12Error("", "The interchange has no IEA trailer."));
        }
        else
        {
            if (iea[2] != isa[13])
            {
                errors.Add(new X12Error("", $"IEA02 control number '{iea[2]}' does not match ISA13 '{isa[13]}'."));
            }

            if (iea[1] != groups.Count.ToString(CultureInfo.InvariantCulture))
            {
                errors.Add(new X12Error("", $"IEA01 says {iea[1]} functional groups but the interchange has {groups.Count}."));
            }
        }

        return new X12Interchange
        {
            Delimiters = delimiters,
            Isa = isa,
            Iea = iea,
            Groups = groups,
            Errors = errors,
        };
    }
}
