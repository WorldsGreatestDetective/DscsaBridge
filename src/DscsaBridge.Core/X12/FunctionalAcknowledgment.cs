using System.Globalization;
using System.Text;

namespace DscsaBridge.X12;

/// <summary>
/// Builds the 997 functional acknowledgment a receiver sends back for every interchange it gets.
/// This is part of what makes EDI "true" EDI: the sender's system waits for the 997 and flags
/// anything that was rejected.
/// </summary>
public static class FunctionalAcknowledgment
{
    /// <summary>
    /// Creates a 997 for <paramref name="received"/>, addressed back to its sender.
    /// Each received transaction set gets an AK2/AK5 pair; it is accepted (A) when it passed the
    /// structural checks and rejected (R) with the matching AK5 syntax error code when it did not.
    /// </summary>
    /// <param name="received">The parsed interchange being acknowledged.</param>
    /// <param name="interchangeControlNumber">The control number for the 997's own ISA/IEA (up to 9 digits).</param>
    /// <param name="now">The time to stamp on the acknowledgment.</param>
    /// <param name="lineBreaks">Put a line break after every segment terminator, which most partners accept and humans prefer.</param>
    public static string Create997(X12Interchange received, int interchangeControlNumber, DateTime now, bool lineBreaks = true)
    {
        ArgumentNullException.ThrowIfNull(received);
        if (interchangeControlNumber is < 0 or > 999_999_999)
        {
            throw new ArgumentOutOfRangeException(nameof(interchangeControlNumber), "An interchange control number has at most 9 digits.");
        }

        var d = received.Delimiters;
        var output = new StringBuilder();
        void Write(params string[] elements)
        {
            output.Append(string.Join(d.Element, elements)).Append(d.Segment);
            if (lineBreaks)
            {
                output.Append('\n');
            }
        }

        var isaControl = interchangeControlNumber.ToString("D9", CultureInfo.InvariantCulture);

        // ISA is fixed-width, so every field keeps its padded length. Sender and receiver are swapped.
        Write(
            "ISA", "00", new string(' ', 10), "00", new string(' ', 10),
            received.ReceiverQualifier, received.ReceiverId.PadRight(15),
            received.SenderQualifier, received.SenderId.PadRight(15),
            now.ToString("yyMMdd", CultureInfo.InvariantCulture),
            now.ToString("HHmm", CultureInfo.InvariantCulture),
            received.Isa[11], received.Isa[12], isaControl, "0", received.Isa[15],
            d.Component.ToString());

        var groupNumber = 0;
        foreach (var group in received.Groups)
        {
            groupNumber++;
            var groupControl = (interchangeControlNumber * 10L + groupNumber).ToString(CultureInfo.InvariantCulture);
            if (groupControl.Length > 9)
            {
                groupControl = groupControl[^9..];
            }

            Write("GS", "FA", group.Gs[3], group.Gs[2],
                now.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
                now.ToString("HHmm", CultureInfo.InvariantCulture),
                groupControl, "X", group.Version);

            var segmentCount = 0;
            void WriteCounted(params string[] elements)
            {
                Write(elements);
                segmentCount++;
            }

            const string transactionControl = "0001";
            WriteCounted("ST", "997", transactionControl);
            WriteCounted("AK1", group.FunctionalIdCode, group.ControlNumber);

            var accepted = 0;
            foreach (var transaction in group.Transactions)
            {
                WriteCounted("AK2", transaction.TransactionSetId, transaction.ControlNumber);
                if (transaction.IsValid)
                {
                    accepted++;
                    WriteCounted("AK5", "A");
                }
                else
                {
                    var code = transaction.Errors.Select(e => e.Code).FirstOrDefault(c => c.Length > 0) ?? "5";
                    WriteCounted("AK5", "R", code);
                }
            }

            var total = group.Transactions.Count;
            var groupStatus = accepted == total ? "A" : accepted == 0 ? "R" : "P";
            var count = total.ToString(CultureInfo.InvariantCulture);
            WriteCounted("AK9", groupStatus, count, count, accepted.ToString(CultureInfo.InvariantCulture));

            segmentCount++; // the SE segment counts itself
            Write("SE", segmentCount.ToString(CultureInfo.InvariantCulture), transactionControl);
            Write("GE", "1", groupControl);
        }

        Write("IEA", groupNumber.ToString(CultureInfo.InvariantCulture), isaControl);
        return output.ToString();
    }
}
