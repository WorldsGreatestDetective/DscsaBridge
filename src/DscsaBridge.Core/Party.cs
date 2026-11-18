namespace DscsaBridge;

/// <summary>A trading partner named in a document, such as the ship-to or the seller.</summary>
/// <param name="Role">The X12 N1 entity code, e.g. ST (ship to), SF (ship from), RE (remit to).</param>
/// <param name="Name">The party name as sent.</param>
/// <param name="IdQualifier">How <paramref name="Id"/> is coded, e.g. UL for a GLN.</param>
/// <param name="Id">The party identifier, e.g. a 13-digit GLN.</param>
public sealed record Party(string Role, string Name, string? IdQualifier, string? Id);
