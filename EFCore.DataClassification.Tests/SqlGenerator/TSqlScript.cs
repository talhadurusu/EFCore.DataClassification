using Microsoft.SqlServer.TransactSql.ScriptDom;
using ScriptDomScript = Microsoft.SqlServer.TransactSql.ScriptDom.TSqlScript;

namespace EFCore.DataClassification.Tests.SqlGenerator;

/// <summary>
/// Parses generated commands with the SQL Server parser, including the dynamic SQL they execute.
/// </summary>
internal static class TSqlScript {
    /// <summary>
    /// Fails on any syntax error and returns the dynamic SQL statements found in the script.
    /// Schema names that are only known at run time are represented by [runtime].
    /// </summary>
    public static IReadOnlyList<string> AssertValid(string sql) {
        var visitor = new DynamicSqlVisitor();
        Parse(sql).Accept(visitor);

        foreach (var inner in visitor.Statements)
            Parse(inner);

        return visitor.Statements;
    }

    /// <summary>
    /// Variable names must stay unique when several commands end up in one batch.
    /// </summary>
    public static void AssertUniqueVariables(string sql) {
        var visitor = new DynamicSqlVisitor();
        Parse(sql).Accept(visitor);

        Assert.Equal(visitor.Variables.Distinct(StringComparer.OrdinalIgnoreCase), visitor.Variables);
    }

    /// <summary>
    /// Fails unless the script is valid and consists of one SELECT statement that creates no table.
    /// </summary>
    public static void AssertSingleSelect(string sql) {
        var script = Assert.IsType<ScriptDomScript>(Parse(sql));
        var statement = Assert.Single(script.Batches.SelectMany(b => b.Statements));

        Assert.Null(Assert.IsType<SelectStatement>(statement).Into);
    }

    private static TSqlFragment Parse(string sql) {
        var fragment = new TSql160Parser(initialQuotedIdentifiers: true).Parse(new StringReader(sql), out var errors);

        Assert.True(errors.Count == 0,
            string.Join(Environment.NewLine, errors.Select(e => $"({e.Line},{e.Column}) {e.Message}")) +
            Environment.NewLine + sql);

        return fragment;
    }

    private sealed class DynamicSqlVisitor : TSqlFragmentVisitor {
        public List<string> Variables { get; } = new();
        public List<string> Statements { get; } = new();

        public override void Visit(DeclareVariableElement node) {
            var name = node.VariableName.Value;
            Variables.Add(name);

            if (name.StartsWith("@__dc_stmt", StringComparison.Ordinal))
                Statements.Add(Evaluate(node.Value));
        }

        private static string Evaluate(ScalarExpression expression)
            => expression switch {
                StringLiteral literal => literal.Value,
                BinaryExpression { BinaryExpressionType: BinaryExpressionType.Add } add
                    => Evaluate(add.FirstExpression) + Evaluate(add.SecondExpression),
                FunctionCall call when call.FunctionName.Value.Equals("QUOTENAME", StringComparison.OrdinalIgnoreCase)
                    => "[runtime]",
                _ => throw new InvalidOperationException($"Unexpected dynamic SQL expression: {expression.GetType().Name}")
            };
    }
}
