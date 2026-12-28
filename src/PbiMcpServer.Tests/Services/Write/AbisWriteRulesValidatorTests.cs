using PbiMcpServer.Services.Write;
using Xunit;

namespace PbiMcpServer.Tests.Services.Write;

public class AbisWriteRulesValidatorTests
{
    private readonly AbisWriteRulesValidator _validator = new();

    [Fact]
    public void MV1_RejectsJoinKindLeft()
    {
        var m = "let a = Table.NestedJoin(t,{\"k\"},u,{\"k\"},\"x\",JoinKind.Left) in a";
        var result = _validator.ValidateM(m, new MValidationContext { TableName = "FACT_X" });
        Assert.Contains(result.Errors, e => e.Rule == "MV-1");
    }

    [Fact]
    public void MV1_AcceptsJoinKindLeftOuter()
    {
        var m = "let a = Table.NestedJoin(t,{\"k\"},u,{\"k\"},\"x\",JoinKind.LeftOuter) in a";
        var result = _validator.ValidateM(m, new MValidationContext { TableName = "FACT_X" });
        Assert.DoesNotContain(result.Errors, e => e.Rule == "MV-1");
    }

    [Fact]
    public void MV2_RejectsJoinKindRight()
    {
        var m = "let a = Table.NestedJoin(t,{\"k\"},u,{\"k\"},\"x\",JoinKind.Right) in a";
        var result = _validator.ValidateM(m, new MValidationContext { TableName = "FACT_X" });
        Assert.Contains(result.Errors, e => e.Rule == "MV-2");
    }

    [Fact]
    public void MV2_AcceptsJoinKindRightOuter()
    {
        var m = "let a = Table.NestedJoin(t,{\"k\"},u,{\"k\"},\"x\",JoinKind.RightOuter) in a";
        var result = _validator.ValidateM(m, new MValidationContext { TableName = "FACT_X" });
        Assert.DoesNotContain(result.Errors, e => e.Rule == "MV-2");
    }

    [Fact]
    public void MV3_RejectsFactCrossModelRefs()
    {
        var m = "let x = DIM_Date in x";
        var result = _validator.ValidateM(m, new MValidationContext { TableName = "FACT_Sales" });
        Assert.Contains(result.Errors, e => e.Rule == "MV-3");
    }

    [Fact]
    public void MV3_AllowedWhenOptInEnabled()
    {
        var m = "let x = DIM_Date in x";
        var result = _validator.ValidateM(m, new MValidationContext { TableName = "FACT_Sales", AllowFactDimRefs = true });
        Assert.DoesNotContain(result.Errors, e => e.Rule == "MV-3");
    }

    [Fact]
    public void MV4_RejectsTableSelectColumnsOnFactRaw()
    {
        var m = "let Source = raw_sales, x = Table.SelectColumns(Source,{\"a\"}) in x";
        var result = _validator.ValidateM(m, new MValidationContext { TableName = "FACT_Sales" });
        Assert.Contains(result.Errors, e => e.Rule == "MV-4");
    }

    [Fact]
    public void MV4_IgnoresNonFactTables()
    {
        var m = "let Source = raw_sales, x = Table.SelectColumns(Source,{\"a\"}) in x";
        var result = _validator.ValidateM(m, new MValidationContext { TableName = "DIM_Date" });
        Assert.DoesNotContain(result.Errors, e => e.Rule == "MV-4");
    }

    [Fact]
    public void MV5_RejectsKeySuffixPattern()
    {
        var m = "let x = [CustomerKey = 1] in x";
        var result = _validator.ValidateM(m, new MValidationContext { TableName = "DIM_Customer" });
        Assert.Contains(result.Errors, e => e.Rule == "MV-5");
    }

    [Fact]
    public void MV5_AcceptsIdtKeyPattern()
    {
        var m = "let x = [idt_customer = 1] in x";
        var result = _validator.ValidateM(m, new MValidationContext { TableName = "DIM_Customer" });
        Assert.DoesNotContain(result.Errors, e => e.Rule == "MV-5");
    }

    [Fact]
    public void MV6_WarnsMissingRawColumns()
    {
        var m = "let Source = raw_sales in Source";
        var result = _validator.ValidateM(m, new MValidationContext
        {
            TableName = "FACT_Sales",
            SourceColumnsByRawTable = new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["raw_sales"] = new[] { "a", "b", "c" }
            }
        });
        Assert.Contains(result.Warnings, e => e.Rule == "MV-6");
    }

    [Fact]
    public void MV6_NoWarningWhenColumnsPresent()
    {
        var m = "let Source = raw_sales, x=[a=1,b=2,c=3] in x";
        var result = _validator.ValidateM(m, new MValidationContext
        {
            TableName = "FACT_Sales",
            SourceColumnsByRawTable = new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["raw_sales"] = new[] { "a", "b", "c" }
            }
        });
        Assert.DoesNotContain(result.Warnings, e => e.Rule == "MV-6");
    }

    [Fact]
    public void MV7_WarnsWhenDimMissingIdtKey()
    {
        var m = "let x = [dim_customer = 1] in x";
        var result = _validator.ValidateM(m, new MValidationContext { TableName = "DIM_Customer" });
        Assert.Contains(result.Warnings, e => e.Rule == "MV-7");
    }

    [Fact]
    public void MV7_NoWarningWhenDimHasIdtKey()
    {
        var m = "let x = [idt_customer = 1] in x";
        var result = _validator.ValidateM(m, new MValidationContext { TableName = "DIM_Customer" });
        Assert.DoesNotContain(result.Warnings, e => e.Rule == "MV-7");
    }

    [Fact]
    public void MV8_WarnsForUnknownModelTableRefs()
    {
        var m = "let x = #\"DIM_Unknown\" in x";
        var result = _validator.ValidateM(m, new MValidationContext
        {
            TableName = "FACT_Sales",
            ModelTableNames = new HashSet<string>(new[] { "DIM_Date", "FACT_Sales" }, StringComparer.OrdinalIgnoreCase)
        });
        Assert.Contains(result.Warnings, e => e.Rule == "MV-8");
    }

    [Fact]
    public void MV8_NoWarningForKnownModelTableRefs()
    {
        var m = "let x = #\"DIM_Date\" in x";
        var result = _validator.ValidateM(m, new MValidationContext
        {
            TableName = "FACT_Sales",
            ModelTableNames = new HashSet<string>(new[] { "DIM_Date", "FACT_Sales" }, StringComparer.OrdinalIgnoreCase)
        });
        Assert.DoesNotContain(result.Warnings, e => e.Rule == "MV-8");
    }
}
