using System.Text.RegularExpressions;
using APCS.Application.Abstractions.Persistence;
using APCS.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace APCS.Application.Features.BatchMockups.Common;

/// <summary>
/// The names of mock-up templates. The database keeps every name unique, and a deleted template stays in it (turned off),
/// as the mock-ups made on it still point to it. So a deleted template gives its name up to the one that asks for it.
/// </summary>
internal static partial class TemplateNames
{
    /// <summary>
    /// Whether the name can be used, by a template in use or a new one: no other template in use has it. A deleted one
    /// that has it is renamed and saved at once, before the name is taken.
    /// </summary>
    public static async Task<bool> TakeAsync(IRepository<MockupTemplate> templates, string name, Guid? excludeId, DateTime now,
        CancellationToken cancellationToken)
    {
        var candidate = name.Trim().ToLowerInvariant();
#pragma warning disable CA1862 // Translated to SQL's lower(), which the unique index is on; a StringComparison is not.
        var owner = await templates.Query()
            .FirstOrDefaultAsync(template => template.Name.ToLower() == candidate && template.Id != excludeId, cancellationToken);
#pragma warning restore CA1862
        if (owner is null)
            return true;
        if (owner.IsActive == true)
            return false;

        owner.Name = Deleted(owner.Name, owner.Id);
        owner.UpdatedAt = now;
        await templates.UpdateAsync(owner, saveChange: true, cancellationToken);
        return true;
    }

    /// <summary>The name a deleted template has once another took its own: its own with a short part of its id.</summary>
    internal static string Deleted(string name, Guid id)
    {
        var suffix = $" (deleted {id.ToString("N")[..8]})";
        return name[..Math.Min(name.Length, MockupRules.MaximumNameLength - suffix.Length)].TrimEnd() + suffix;
    }

    /// <summary>
    /// The name a template was given, also once it was deleted and another took it: a shared template is named after the
    /// Printify product it shows, and its mock-ups are still looked up by that.
    /// </summary>
    public static string Given(string name) => DeletedSuffix().Replace(name, string.Empty);

    [GeneratedRegex(@" \(deleted [0-9a-f]{8}\)$")]
    private static partial Regex DeletedSuffix();
}
