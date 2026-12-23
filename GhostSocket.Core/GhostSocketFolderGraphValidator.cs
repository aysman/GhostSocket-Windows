using System;
using System.Collections.Generic;
using System.Linq;

namespace GhostSocket.Core;

public sealed record GhostSocketFolderNode(Guid Id, Guid? ParentId, string Name, string? FullPath = null);

public enum GhostSocketFolderGraphErrorKind
{
    DuplicateId,
    SelfParent,
    MissingParent,
    CycleDetected
}

public sealed class GhostSocketFolderGraphException : Exception
{
    public GhostSocketFolderGraphErrorKind Kind { get; }
    public Guid? AffectedId { get; }

    public GhostSocketFolderGraphException(GhostSocketFolderGraphErrorKind kind, string message, Guid? affectedId = null)
        : base(message)
    {
        Kind = kind;
        AffectedId = affectedId;
    }
}

/// <summary>
/// Walidacja grafu folderów: wykrywa duplikaty ID, self-parent, brakujących rodziców oraz cykle (A -> B -> A).
/// </summary>
public static class GhostSocketFolderGraphValidator
{
    private enum VisitState { Visiting, Completed }

    public static void Validate(IReadOnlyList<GhostSocketFolderNode> folders)
    {
        var byId = new Dictionary<Guid, GhostSocketFolderNode>(folders.Count);

        foreach (var folder in folders)
        {
            if (!byId.TryAdd(folder.Id, folder))
            {
                throw new GhostSocketFolderGraphException(
                    GhostSocketFolderGraphErrorKind.DuplicateId,
                    $"Hierarchia folderów zawiera zduplikowane ID '{folder.Id}'.",
                    folder.Id);
            }
        }

        foreach (var folder in folders)
        {
            if (folder.ParentId == folder.Id)
            {
                throw new GhostSocketFolderGraphException(
                    GhostSocketFolderGraphErrorKind.SelfParent,
                    $"Niepoprawna hierarchia folderów: '{Describe(folder)}' wskazuje sam na siebie jako folder nadrzędny.",
                    folder.Id);
            }

            if (folder.ParentId is { } parentId && !byId.ContainsKey(parentId))
            {
                throw new GhostSocketFolderGraphException(
                    GhostSocketFolderGraphErrorKind.MissingParent,
                    $"Niepoprawna hierarchia folderów: '{Describe(folder)}' odwołuje się do nieistniejącego rodzica '{parentId}'.",
                    parentId);
            }
        }

        var states = new Dictionary<Guid, VisitState>(folders.Count);
        foreach (var start in folders)
        {
            if (states.GetValueOrDefault(start.Id) == VisitState.Completed)
                continue;
            ValidateParentChainIteratively(start, byId, states);
        }
    }

    public static void ValidateRoots(IEnumerable<MRNGNode> roots)
    {
        var nodes = new List<GhostSocketFolderNode>();
        foreach (var root in roots)
        {
            foreach (var n in root.SelfAndDescendants())
            {
                if (!n.IsContainer) continue;
                Guid id = Guid.TryParse(n.Id, out var parsedId) ? parsedId : Guid.Empty;
                Guid? parentId = n.Parent is not null && Guid.TryParse(n.Parent.Id, out var pid) ? pid : null;
                nodes.Add(new GhostSocketFolderNode(id, parentId, n.Name));
            }
        }
        Validate(nodes);
    }

    private static void ValidateParentChainIteratively(
        GhostSocketFolderNode start,
        Dictionary<Guid, GhostSocketFolderNode> byId,
        Dictionary<Guid, VisitState> states)
    {
        var chain = new List<GhostSocketFolderNode>();
        var chainIndex = new Dictionary<Guid, int>();
        GhostSocketFolderNode? current = start;

        while (current is not null)
        {
            if (states.GetValueOrDefault(current.Id) == VisitState.Completed)
                break;

            if (chainIndex.TryGetValue(current.Id, out int cycleStartIndex))
            {
                var cycleNodes = chain.Skip(cycleStartIndex).Append(current);
                string formatted = string.Join(" -> ", cycleNodes.Select(Describe));
                throw new GhostSocketFolderGraphException(
                    GhostSocketFolderGraphErrorKind.CycleDetected,
                    $"Wykryto cykl w hierarchii folderów: {formatted}.",
                    current.Id);
            }

            chainIndex[current.Id] = chain.Count;
            chain.Add(current);
            states[current.Id] = VisitState.Visiting;

            current = current.ParentId is { } pid && byId.TryGetValue(pid, out var parent)
                ? parent
                : null;
        }

        foreach (var node in chain)
            states[node.Id] = VisitState.Completed;
    }

    private static string Describe(GhostSocketFolderNode folder) =>
        !string.IsNullOrWhiteSpace(folder.FullPath)
            ? $"{folder.FullPath} ({folder.Id})"
            : $"{folder.Name} ({folder.Id})";
}
