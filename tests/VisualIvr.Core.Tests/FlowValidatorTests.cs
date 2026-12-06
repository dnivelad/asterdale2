using VisualIvr.Core.Flows;

namespace VisualIvr.Core.Tests;

public class FlowValidatorTests
{
    [Fact]
    public void DemoFlowIsValid()
    {
        var flow = TestFlows.LoadDemo();
        Assert.Empty(FlowValidator.Validate(flow));
    }

    [Fact]
    public void ReportsMissingTargetsDuplicateKeysAndBadKeys()
    {
        var flow = TestFlows.Parse("""
        {
          "id": "bad", "name": "Bad", "start": "nope",
          "nodes": {
            "m": { "type": "menu", "title": "M", "prompt": "p",
                   "options": [ { "key": "1", "label": "a", "next": "ghost" },
                                { "key": "1", "label": "b", "next": "m" },
                                { "key": "12", "label": "c", "next": "m" } ] },
            "t": { "type": "transfer", "title": "T", "prompt": "p" }
          }
        }
        """);

        var errors = FlowValidator.Validate(flow);

        Assert.Contains(errors, e => e.Contains("Start node 'nope'"));
        Assert.Contains(errors, e => e.Contains("missing node 'ghost'"));
        Assert.Contains(errors, e => e.Contains("key '1' more than once"));
        Assert.Contains(errors, e => e.Contains("invalid key '12'"));
        Assert.Contains(errors, e => e.Contains("Transfer 't' has no endpoint"));
    }

    [Fact]
    public void RejectsLoopsOfMessageNodes()
    {
        var flow = TestFlows.Parse("""
        {
          "id": "loop", "name": "Loop", "start": "a",
          "nodes": {
            "a": { "type": "message", "title": "A", "prompt": "p", "next": "b" },
            "b": { "type": "message", "title": "B", "prompt": "p", "next": "a" }
          }
        }
        """);

        Assert.Contains(FlowValidator.Validate(flow), e => e.Contains("loop of message nodes"));
    }

    [Fact]
    public void ParseThrowsOnInvalidFlow()
    {
        var ex = Assert.Throws<FlowValidationException>(() => Flow.Parse("""
            { "id": "x", "name": "X", "start": "missing", "nodes": { "a": { "type": "hangup", "title": "A", "prompt": "bye" } } }
            """));
        Assert.Single(ex.Errors);
    }
}
