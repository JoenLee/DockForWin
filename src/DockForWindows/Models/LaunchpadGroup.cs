using System;
using System.Collections.Generic;
using System.Linq;

namespace DockForWindows.Models;

public sealed class LaunchpadGroup
{
    public string Name { get; set; } = "";
    public List<string> Targets { get; set; } = new();

    internal static List<LaunchpadGroup> Copy(IEnumerable<LaunchpadGroup>? groups)
    {
        if (groups is null) return new();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return groups.Where(g => g is not null && !string.IsNullOrWhiteSpace(g.Name) && names.Add(g.Name.Trim()))
            .Select(g => new LaunchpadGroup { Name = g.Name.Trim(), Targets = (g.Targets ?? new()).Where(t => !string.IsNullOrWhiteSpace(t))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList() }).ToList();
    }
}
