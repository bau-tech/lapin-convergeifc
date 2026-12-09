using Lapin.ConvergeIfc;

namespace Lapin.ConvergeIfc.Tests;

/// <summary>The Lapin file kept with an IFC: its name, and which of its versions goes with which version of the IFC.</summary>
public sealed class ConvergeNativeTests
{
    static readonly DateTime T0 = new(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);
    static ConvergeVersion V(int no, int minutes) => new(no, $"P01.{no}", "", 1, T0.AddMinutes(minutes), null, false);

    [Theory]
    [InlineData("Haus.ifc", "Haus.lapin")]
    [InlineData("Haus.IFCZIP", "Haus.lapin")]
    [InlineData("Haus.v2.ifc", "Haus.v2.lapin")]
    [InlineData("folder/Haus.ifc", "Haus.lapin")]
    [InlineData(".ifc", "model.lapin")]
    public void The_lapin_file_is_named_after_the_ifc(string ifc, string expected) => Assert.Equal(expected, ConvergeNative.FileName(ifc));

    [Fact]
    public void A_lapin_file_sent_right_after_the_ifc_goes_with_it()
    {
        var ifc = new[] { V(1, 0), V(2, 60) };
        var native = new[] { V(1, 1), V(2, 61) };
        Assert.Equal(1, ConvergeNative.Match(ifc, native, 1)?.VersionNo);
        Assert.Equal(2, ConvergeNative.Match(ifc, native, 2)?.VersionNo);
    }

    [Fact]
    public void The_newest_lapin_file_of_the_span_wins()
    {
        // The IFC did not change in between (nothing sent), the project did: two Lapin files after IFC version 1.
        var ifc = new[] { V(1, 0), V(2, 100) };
        var native = new[] { V(1, 1), V(2, 30), V(3, 101) };
        Assert.Equal(2, ConvergeNative.Match(ifc, native, 1)?.VersionNo);
        Assert.Equal(3, ConvergeNative.Match(ifc, native, 2)?.VersionNo);
    }

    [Fact]
    public void An_ifc_from_another_program_has_no_lapin_file()
    {
        // Version 2 came from elsewhere (no Lapin file after it): the old Lapin file is not its original.
        var ifc = new[] { V(1, 0), V(2, 60) };
        var native = new[] { V(1, 1) };
        Assert.NotNull(ConvergeNative.Match(ifc, native, 1));
        Assert.Null(ConvergeNative.Match(ifc, native, 2));
    }

    [Fact]
    public void A_lapin_file_before_the_ifc_is_not_its_original()
    {
        Assert.Null(ConvergeNative.Match([V(1, 10)], [V(1, 0)], 1));
    }

    [Fact]
    public void The_server_may_list_versions_newest_first_and_without_dates()
    {
        var ifc = new[] { V(2, 60), V(1, 0) };
        var native = new[] { V(2, 61), V(1, 1) };
        Assert.Equal(1, ConvergeNative.Match(ifc, native, 1)?.VersionNo);
        Assert.Null(ConvergeNative.Match(ifc, [new ConvergeVersion(1, "P01.1", "", 1, null, null, false)], 1));
        Assert.Null(ConvergeNative.Match(ifc, native, 9));
    }

    [Fact]
    public void Only_a_file_the_connector_kept_can_be_opened_or_shown()
    {
        var kept = ConvergeServer.KeptPath("00000000-test-kept", "Hall.lapin");
        File.WriteAllText(kept, "x");
        var other = Path.Combine(Path.GetTempPath(), "Hall.lapin");
        File.WriteAllText(other, "x");
        try
        {
            Assert.Equal(Path.GetFullPath(kept), ConvergeNative.Kept(kept, lapinOnly: true));
            Assert.Throws<Lapin.Platform.CommandException>(() => ConvergeNative.Kept(other, lapinOnly: true));   // somewhere else
            Assert.Throws<Lapin.Platform.CommandException>(() => ConvergeNative.Kept(Path.Combine(Path.GetDirectoryName(kept)!, "..", "..", "x.lapin"), lapinOnly: true));
            Assert.Throws<Lapin.Platform.CommandException>(() => ConvergeNative.Kept(null, lapinOnly: false));
            Assert.Throws<Lapin.Platform.CommandException>(() => ConvergeNative.Kept(Path.Combine(Path.GetDirectoryName(kept)!, "missing.lapin"), lapinOnly: true));
            var ifc = Path.ChangeExtension(kept, ".ifc");
            File.WriteAllText(ifc, "x");
            Assert.Equal(Path.GetFullPath(ifc), ConvergeNative.Kept(ifc, lapinOnly: false));   // shown, not opened
            Assert.Throws<Lapin.Platform.CommandException>(() => ConvergeNative.Kept(ifc, lapinOnly: true));
        }
        finally { File.Delete(other); Directory.Delete(Path.GetDirectoryName(kept)!, true); }
    }
}
