using AwesomeAssertions;
using PinataLayout.DocumentObjectModel.Tables;
using PinataLayout.DocumentObjectModel.Visitors;
using TUnit.Core;

namespace PinataLayout.DocumentObjectModel.Tests;

/// <summary>
///   A cell merged right or down is drawn to the far side of the last cell it covers, so the far
///   edge has three sources: what the far cell sets itself, what the merged cell sets itself, and
///   what the far cell inherits from its row, column and table. Each setting of the border - width,
///   style, colour, visibility - is taken from the first of those that sets it, on its own.
/// </summary>
public class MergedCellBorderPrecedenceTests
{
    public enum Edge { Right, Bottom }

    public enum Source { Table, Row, Column }

    public enum Setting { Width, Style, Color, Visible }

    private enum Tier { Inherited, Merged, Far }

    [Test, MatrixDataSource]
    public void TheMergedCellsOwnSettingBeatsWhatTheFarCellInherits(Edge edge, Source source, Setting setting)
    {
        var table = TwoByTwo(edge, out var merged, out var far);
        var inherited = source switch
        {
            Source.Table => table.Borders,
            Source.Row => far.Row.Borders,
            _ => far.Column.Borders
        };
        SetAll(Side(inherited, edge), Tier.Inherited);
        Set(Side(merged.Borders, edge), setting, Tier.Merged);

        var border = FarEdgeAfterFlattening(table, merged, edge);

        foreach (var each in AllSettings)
            ShouldHold(border, each, each == setting ? Tier.Merged : Tier.Inherited);
    }

    [Test, MatrixDataSource]
    public void TheFarCellsOwnSettingBeatsTheMergedCellsAndTheRestStay(Edge edge, Setting setting)
    {
        var table = TwoByTwo(edge, out var merged, out var far);
        SetAll(Side(table.Borders, edge), Tier.Inherited);
        SetAll(Side(merged.Borders, edge), Tier.Merged);
        Set(Side(far.Borders, edge), setting, Tier.Far);

        var border = FarEdgeAfterFlattening(table, merged, edge);

        foreach (var each in AllSettings)
            ShouldHold(border, each, each == setting ? Tier.Far : Tier.Merged);
    }

    private static readonly Setting[] AllSettings = [Setting.Width, Setting.Style, Setting.Color, Setting.Visible];

    private static Table TwoByTwo(Edge edge, out Cell merged, out Cell far)
    {
        var table = new Document().AddSection().AddTable();
        table.AddColumn();
        table.AddColumn();
        table.AddRow();
        table.AddRow();
        merged = table[0, 0];
        if (edge == Edge.Right)
        {
            merged.MergeRight = 1;
            far = table[0, 1];
        }
        else
        {
            merged.MergeDown = 1;
            far = table[1, 0];
        }
        return table;
    }

    private static Border FarEdgeAfterFlattening(Table table, Cell merged, Edge edge)
    {
        new PdfFlattenVisitor().Visit(table.Document);
        var borders = new MergedCellList(table).GetEffectiveBorders(merged);
        return Side(borders, edge);
    }

    private static Border Side(Borders borders, Edge edge) => edge == Edge.Right ? borders.Right : borders.Bottom;

    private static void SetAll(Border border, Tier tier)
    {
        foreach (var setting in AllSettings)
            Set(border, setting, tier);
    }

    private static void Set(Border border, Setting setting, Tier tier)
    {
        switch (setting)
        {
            case Setting.Width: border.Width = WidthOf(tier); break;
            case Setting.Style: border.Style = StyleOf(tier); break;
            case Setting.Color: border.Color = ColorOf(tier); break;
            default: border.Visible = VisibleOf(tier); break;
        }
    }

    private static void ShouldHold(Border border, Setting setting, Tier tier)
    {
        var because = $"the {setting} of the far edge comes from the {tier} border";
        switch (setting)
        {
            case Setting.Width: border.Width.Point.Should().BeApproximately(WidthOf(tier).Point, 1e-4, because); break;
            case Setting.Style: border.Style.Should().Be(StyleOf(tier), because); break;
            case Setting.Color: border.Color.Should().Be(ColorOf(tier), because); break;
            default: border.Visible.Should().Be(VisibleOf(tier), because); break;
        }
    }

    // The far cell's own values are the ones #518 says must still win: no width, and hidden.
    private static Unit WidthOf(Tier tier) => tier switch { Tier.Inherited => 0.5, Tier.Merged => 2, _ => 0 };

    private static BorderStyle StyleOf(Tier tier) =>
        tier switch { Tier.Inherited => BorderStyle.Single, Tier.Merged => BorderStyle.Dot, _ => BorderStyle.DashLargeGap };

    private static Color ColorOf(Tier tier) => tier switch { Tier.Inherited => Colors.Blue, Tier.Merged => Colors.Red, _ => Colors.Green };

    private static bool VisibleOf(Tier tier) => tier == Tier.Merged;
}
