using CSharPN.Core;
using FluentAssertions;
using Xunit;

namespace CSharPN.Core.Tests;

/// <summary>
/// Hierarchical CPN (Jensen &amp; Kristensen 2009, Chapter 5): a sub-page is connected to its
/// parent through port places, each assigned to a socket place of the parent. See
/// SEMANTICS.md §7.
/// </summary>
public class HierarchyTests
{
    /// <summary>A page with one port and one transition that either takes from or adds to it.</summary>
    private sealed class OnePortPage : CpnPage
    {
        public OnePortPage(Place<int> socket, PortType type, bool takes, bool adds) : base("Page")
        {
            _ = type switch
            {
                PortType.In  => In(socket),
                PortType.Out => Out(socket),
                _            => InOut(socket),
            };
            var local = AddPlace("Local", Multiset.Of(7));
            var x = new Var<int>("x");
            var t = AddTransition("T");
            t = takes ? t.Input(socket, x) : t.Input(local, x);
            if (adds) t.Output(socket, () => x.Val);
            t.Build();
        }
    }

    private static (HierarchicalCpnModel Model, Place<int> Socket) Parent()
    {
        var model = new HierarchicalCpnModel("Top");
        return (model, model.AddPlace("Socket", Multiset.Of(1)));
    }

    [Fact]
    public void A_page_takes_tokens_from_an_In_port_and_adds_tokens_to_an_Out_port()
    {
        var (model, socket) = Parent();
        model.AddSubPage(new OnePortPage(socket, PortType.In, takes: true, adds: false), "Sub");

        var (model2, socket2) = Parent();
        model2.AddSubPage(new OnePortPage(socket2, PortType.Out, takes: false, adds: true), "Sub");

        model.Transitions.Should().ContainSingle();
        model2.Transitions.Should().ContainSingle();
    }

    [Fact]
    public void A_page_cannot_add_tokens_to_an_In_port()
    {
        var (model, socket) = Parent();
        var act = () => model.AddSubPage(new OnePortPage(socket, PortType.In, takes: true, adds: true), "Sub");

        act.Should().Throw<InvalidOperationException>().WithMessage("*adds tokens to \"Socket\"*In port*");
        model.Transitions.Should().BeEmpty("a rejected page leaves the model untouched");
        model.Places.Should().ContainSingle();
    }

    [Fact]
    public void A_page_cannot_take_tokens_from_an_Out_port()
    {
        var (model, socket) = Parent();
        var act = () => model.AddSubPage(new OnePortPage(socket, PortType.Out, takes: true, adds: false), "Sub");

        act.Should().Throw<InvalidOperationException>().WithMessage("*takes tokens from \"Socket\"*Out port*");
    }

    [Fact]
    public void An_InOut_port_can_be_used_in_both_directions()
    {
        var (model, socket) = Parent();
        model.AddSubPage(new OnePortPage(socket, PortType.InOut, takes: true, adds: true), "Sub");

        var t = model.Transitions.Single();
        t.GetEnabledBindings().Should().ContainSingle();
    }
}
