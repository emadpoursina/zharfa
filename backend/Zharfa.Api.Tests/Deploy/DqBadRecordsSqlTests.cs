namespace Zharfa.Api.Tests.Deploy;

/// <summary>
/// T087 (tester flow9, FR-012/US6 AC1): <c>dq_bad_records.py</c> must emit loadable T-SQL. EXEC
/// cannot take expressions, so the cloned financial rows (records 17–30) previously crashed
/// <c>sqlcmd -b</c> with <c>EXEC #dq_clone …, CAST(@fNN AS nvarchar(100))</c> — a syntax error
/// inherited from the Phase 6 records 17–23 and extended to the Phase 8 records 24–30 — which
/// aborted dq-apply.sql before any Release 2 bad record was seeded. The generator now declares
/// <c>@kNN nvarchar(100) = CAST(@fNN AS nvarchar(100))</c> before each EXEC and passes the
/// variable to the EXEC, the <c>UPDATE … WHERE</c> and the <c>SimDqSeed</c> INSERT. Pinned at the
/// source (running the generator against a map stays a developer/tester step; the file is copied
/// to the test output by the csproj).
/// </summary>
public class DqBadRecordsSqlTests
{
    private static IEnumerable<string> Lines() =>
        File.ReadLines(Path.Combine(AppContext.BaseDirectory, "deploy", "dq_bad_records.py"));

    [Fact]
    public void No_clone_exec_passes_an_expression()
    {
        // EXEC arguments must be variables or literals: any CAST() (or other expression) inside an
        // `EXEC #dq_clone …` line is the exact T-SQL syntax error that aborted dq-apply.sql.
        var offenders = Lines()
            .Where(line => line.Contains("EXEC #dq_clone") && line.Contains("CAST("))
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void Financial_clones_cast_their_keys_into_declared_variables()
    {
        // The fix: financial_record() declares one @kNN per record and reuses it for the EXEC, the
        // UPDATE ... WHERE and the SimDqSeed INSERT (records 17–29 through the function).
        var text = string.Join('\n', Lines());

        Assert.Contains("DECLARE @k{n} nvarchar(100) = CAST(@f{n} AS nvarchar(100));", text);
        Assert.Contains("EXEC #dq_clone {nstr(entity.obj)}, {nstr(keycol)}, {template_var}, @k{n};", text);
        Assert.Contains("WHERE {br(keycol)} = @k{n};", text);
        Assert.Contains("{nstr(entity.obj)}, @k{n}, N'flagged', {nstr(issue)}, {nstr(note)});", text);
    }

    [Fact]
    public void The_record_30_control_clone_uses_the_same_declared_variable_pattern()
    {
        // The cancelled-control record 30 is emitted inline, not through financial_record(): it needs
        // the same declared-variable treatment so the control row loads under sqlcmd -b.
        var text = string.Join('\n', Lines());

        Assert.Contains("DECLARE @k30 nvarchar(100) = CAST(@f30 AS nvarchar(100));", text);
        Assert.Contains("@tRecDoc, @k30;", text);
        Assert.Contains("WHERE {br(ctx.rec_doc.col('key'))} = @k30;", text);
        Assert.Contains("{nstr(ctx.rec_doc.obj)}, @k30, N'control', {nstr(rec_doc_unknown)},", text);
    }
}
