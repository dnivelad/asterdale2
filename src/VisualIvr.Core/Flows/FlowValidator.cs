namespace VisualIvr.Core.Flows;

public sealed class FlowValidationException(IReadOnlyList<string> errors)
    : Exception("Invalid flow: " + string.Join(" ", errors))
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

public static class FlowValidator
{
    private const string ValidKeys = "0123456789*#";

    public static IReadOnlyList<string> Validate(Flow flow)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(flow.Id) || flow.Id.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')))
            errors.Add("Flow id must be non-empty and contain only letters, digits, '-' or '_' (it is used in sound file paths).");

        if (flow.Nodes is null || flow.Nodes.Count == 0)
        {
            errors.Add("Flow has no nodes.");
            return errors;
        }

        if (!flow.Nodes.ContainsKey(flow.Start))
            errors.Add($"Start node '{flow.Start}' does not exist.");

        foreach (var (id, node) in flow.Nodes)
        {
            if (id.StartsWith('_') || id.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')))
                errors.Add($"Node id '{id}' must use letters, digits, '-' or '_' and must not start with '_'.");

            if (string.IsNullOrWhiteSpace(node.Prompt))
                errors.Add($"Node '{id}' has no prompt.");

            switch (node.Type)
            {
                case NodeType.Menu:
                    if (node.Options.Count == 0)
                        errors.Add($"Menu '{id}' has no options.");
                    foreach (var dup in node.Options.GroupBy(o => o.Key).Where(g => g.Count() > 1))
                        errors.Add($"Menu '{id}' uses key '{dup.Key}' more than once.");
                    foreach (var option in node.Options)
                    {
                        if (option.Key.Length != 1 || !ValidKeys.Contains(option.Key[0]))
                            errors.Add($"Menu '{id}' has invalid key '{option.Key}' (use one of {ValidKeys}).");
                        if (!flow.Nodes.ContainsKey(option.Next))
                            errors.Add($"Menu '{id}' option '{option.Key}' points to missing node '{option.Next}'.");
                    }
                    break;

                case NodeType.Message:
                    if (node.Next is null || !flow.Nodes.ContainsKey(node.Next))
                        errors.Add($"Message '{id}' must have a 'next' that exists.");
                    break;

                case NodeType.Transfer:
                    if (string.IsNullOrWhiteSpace(node.Endpoint))
                        errors.Add($"Transfer '{id}' has no endpoint.");
                    break;
            }
        }

        // A chain of message nodes must eventually reach something that waits or ends the call.
        foreach (var (id, node) in flow.Nodes.Where(n => n.Value.Type == NodeType.Message))
        {
            var seen = new HashSet<string> { id };
            var current = node;
            while (current is { Type: NodeType.Message, Next: not null } && flow.Nodes.TryGetValue(current.Next, out var next))
            {
                if (!seen.Add(current.Next))
                {
                    errors.Add($"Message '{id}' is part of a loop of message nodes that never waits for input.");
                    break;
                }
                current = next;
            }
        }

        return errors;
    }

    public static void EnsureValid(Flow flow)
    {
        var errors = Validate(flow);
        if (errors.Count > 0)
            throw new FlowValidationException(errors);
    }
}
