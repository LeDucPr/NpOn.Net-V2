using System.Diagnostics;
using Common.Extensions.NpOn.CommonBaseDomain;
using Common.Extensions.NpOn.CommonBaseDomain.Attributes;
using Common.Extensions.NpOn.HandleFlow.Attributes;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.DbFactories.NpOn.CassandraFactory;
using Common.Infrastructures.DbFactories.NpOn.ClickHouseFactory;
using Common.Infrastructures.DbFactories.NpOn.MssqlFactory;
using Common.Infrastructures.DbFactories.NpOn.MySqlFactory;
using Common.Infrastructures.DbFactories.NpOn.Neo4jDbFactory;
using Common.Infrastructures.NpOn.MySqlExtCm.Results;
using Xunit;

namespace NpOn.Core.Tests;

public enum EIlTestState : short
{
    Idle = 0,
    Running = 1,
    Completed = 2
}

[TableLoader("npon_il_domain_test")]
public record IlDomainWithFieldsAndEnums : BaseDomain
{
    [Field("id")] [Pk("id")] public Guid Id { get; set; }
    [Field("code")] public string? Code { get; set; }
    [Field("state")] public EIlTestState State { get; set; }
    [Field("opt_state")] public EIlTestState? OptionalState { get; set; }
    [Field("public_counter")] public int PublicCounter;

    public string WriteOnlyProp { set { _ = value; } }

    protected override void FieldMapper() { }
}

[Collection("DriverGcBenchmarks")]
public class DomainIlEmitExtensionsTests
{
    [Fact]
    public void DomainMetadataCache_PropertiesFieldsEnums_ShouldUseCompiledGetters_WithZeroGcGen2()
    {
        var id = Guid.NewGuid();
        var item = new IlDomainWithFieldsAndEnums
        {
            Id = id,
            Code = "DEV-01",
            State = EIlTestState.Completed,
            OptionalState = EIlTestState.Running,
            PublicCounter = 77
        };

        var m1 = DomainMetadataCache.GetMetadata(typeof(IlDomainWithFieldsAndEnums));
        var m2 = DomainMetadataCache.GetMetadata(typeof(IlDomainWithFieldsAndEnums));
        Assert.Same(m1, m2);
        Assert.Equal("npon_il_domain_test", m1.TableName);
        Assert.Equal(["id"], m1.PrimaryKeys);
        Assert.Equal(["id", "code", "state", "opt_state", "public_counter"], m1.ColumnNames);

        Assert.Equal(id, m1.Getters[0](item));
        Assert.Equal("DEV-01", m1.Getters[1](item));
        Assert.Equal(EIlTestState.Completed, m1.Getters[2](item));
        Assert.Equal(EIlTestState.Running, m1.Getters[3](item));
        Assert.Equal(77, m1.Getters[4](item));
        Assert.Equal(id, m1.PrimaryKeyGetters[0](item));

        // 10,000-iteration zero-GC-Gen2 check
        for (int i = 0; i < 200; i++)
        {
            _ = m1.Getters[4](item);
        }

        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        int g2Before = GC.CollectionCount(2);
        var sw = Stopwatch.StartNew();
        long sum = 0;
        for (int i = 0; i < 10_000; i++)
        {
            sum += (int)m1.Getters[4](item)!;
        }
        sw.Stop();
        int g2Delta = GC.CollectionCount(2) - g2Before;

        Assert.Equal(770_000, sum);
        Assert.Equal(0, g2Delta);
    }

    [Fact]
    public void AllBaseDomainExtensions_ShouldBuildParamsUsingIlEmitGetters_IncludingNullableEnumsAndFields()
    {
        var id = Guid.NewGuid();
        var item = new IlDomainWithFieldsAndEnums
        {
            Id = id,
            Code = "NODE-9",
            State = EIlTestState.Completed,
            OptionalState = EIlTestState.Running,
            PublicCounter = 99
        };
        var itemWithNullOpt = new IlDomainWithFieldsAndEnums
        {
            Id = id,
            Code = "NODE-10",
            State = EIlTestState.Running,
            OptionalState = null,
            PublicCounter = 12
        };
        List<BaseDomain> list = [item, itemWithNullOpt];

        // 1. ClickHouse ToClickHouseBulkRows (Nullable<TEnum> support) & SQL Builders
        var (chTable, chCols, chRows) = new List<IlDomainWithFieldsAndEnums> { item, itemWithNullOpt }.ToClickHouseBulkRows();
        Assert.Equal("npon_il_domain_test", chTable);
        Assert.Equal(5, chCols.Length);
        Assert.IsType<short>(chRows[0][2]);
        Assert.Equal((short)2, chRows[0][2]);
        Assert.IsType<short>(chRows[0][3]);
        Assert.Equal((short)1, chRows[0][3]);
        Assert.Null(chRows[1][3]);
        Assert.Equal(99, chRows[0][4]);

        var (chInsSql, chInsParams) = list.ToClickHouseParamsInsert(isUseDefaultWhenNull: true);
        Assert.Contains("INSERT INTO npon_il_domain_test", chInsSql);
        Assert.NotEmpty(chInsParams);
        var (chUpdSql, chUpdParams) = list.ToClickHouseParamsUpdate();
        Assert.Contains("ALTER TABLE npon_il_domain_test UPDATE", chUpdSql);
        Assert.NotEmpty(chUpdParams);
        var (chDelSql, chDelParams) = list.ToClickHouseParamsDelete();
        Assert.Contains("ALTER TABLE npon_il_domain_test DELETE WHERE", chDelSql);
        Assert.NotEmpty(chDelParams);

        // 2. MSSQL
        var (msInsSql, msInsParams) = list.ToMssqlParamsInsert(isUseDefaultWhenNull: true);
        Assert.Contains("INSERT INTO [npon_il_domain_test]", msInsSql);
        Assert.NotEmpty(msInsParams);
        var (msUpdSql, _) = list.ToMssqlParamsUpdate();
        Assert.Contains("UPDATE [npon_il_domain_test] SET", msUpdSql);
        var (msMergeSql, _) = list.ToMssqlParamsMerge();
        Assert.Contains("MERGE INTO [npon_il_domain_test]", msMergeSql);
        var (msDelSql, _) = list.ToMssqlParamsDelete();
        Assert.Contains("DELETE FROM [npon_il_domain_test]", msDelSql);

        // 3. MySQL
        var (myInsSql, myInsParams) = list.ToMySqlParamsInsert(isUseDefaultWhenNull: true);
        Assert.Contains("INSERT INTO npon_il_domain_test", myInsSql);
        Assert.NotEmpty(myInsParams);
        var (myUpdSql, _) = list.ToMySqlParamsUpdate();
        Assert.Contains("UPDATE npon_il_domain_test SET", myUpdSql);
        var (myMergeSql, _) = list.ToMySqlParamsMerge();
        Assert.DoesNotContain("ON CONFLICT", myMergeSql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("EXCLUDED", myMergeSql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ON DUPLICATE KEY UPDATE", myMergeSql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("AS __npon_new", myMergeSql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("`npon_il_domain_test`", myMergeSql, StringComparison.OrdinalIgnoreCase);
        var (myDelSql, _) = list.ToMySqlParamsDelete();
        Assert.Contains("DELETE FROM npon_il_domain_test", myDelSql);

        // TableMySqlExtensions.ToMySqlParamsMerge must emit MySQL backticks + ON DUPLICATE KEY UPDATE (BUG-T5-01)
        var tableCells = new Dictionary<string, Common.Extensions.NpOn.ICommonDb.DbResults.INpOnCell>
        {
            ["id"] = new NpOnCell<Guid>(item.Id, System.Data.DbType.Guid, "char(36)", isPrimaryKey: true),
            ["code"] = new NpOnCell<string>("NODE-9", System.Data.DbType.String, "varchar(64)")
        };
        var mockTable = new MockTableWrapper([new MockRowWrapper(tableCells)]);
        var (tblMyMergeSql, tblMyParams) = mockTable.ToMySqlParamsMerge("npon_il_domain_test");
        Assert.DoesNotContain("ON CONFLICT", tblMyMergeSql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("EXCLUDED", tblMyMergeSql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"", tblMyMergeSql, StringComparison.Ordinal);
        Assert.Contains("INSERT INTO `npon_il_domain_test` (`id`, `code`)", tblMyMergeSql);
        Assert.Contains("AS __npon_new ON DUPLICATE KEY UPDATE `code` = __npon_new.`code`", tblMyMergeSql);
        Assert.Equal(2, tblMyParams.Count);

        // 4. Cassandra
        var (casInsSql, casInsParams) = list.ToCassandraParamsInsert(isUseDefaultWhenNull: true);
        Assert.Contains("INSERT INTO npon_il_domain_test", casInsSql);
        Assert.NotEmpty(casInsParams);
        var (casUpdSql, _) = list.ToCassandraParamsUpdate();
        Assert.Contains("UPDATE npon_il_domain_test SET", casUpdSql);
        var (casDelSql, _) = list.ToCassandraParamsDelete();
        Assert.Contains("DELETE FROM npon_il_domain_test", casDelSql);

        // 5. Neo4J
        var (neoCreateSql, neoCreateParams) = list.ToNeo4JParamsCreate(isUseDefaultWhenNull: true);
        Assert.Contains("CREATE (n:`npon_il_domain_test`)", neoCreateSql);
        Assert.True(neoCreateParams.ContainsKey("props"));
        var (neoUpdSql, _) = list.ToNeo4JParamsUpdate();
        Assert.Contains("SET n += update.props", neoUpdSql);
        var (neoMergeSql, _) = list.ToNeo4JParamsMerge();
        Assert.Contains("MERGE (n:`npon_il_domain_test`", neoMergeSql);
        var (neoDelSql, _) = list.ToNeo4JParamsDelete();
        Assert.Contains("DETACH DELETE n", neoDelSql);

        // 10,000-iteration Gen2 = 0 check across parameter builders
        List<BaseDomain> singleList = [item];
        _ = singleList.ToMssqlParamsInsert();
        _ = singleList.ToMySqlParamsInsert();
        _ = singleList.ToClickHouseParamsInsert();
        _ = singleList.ToCassandraParamsInsert();
        _ = singleList.ToNeo4JParamsCreate();

        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        int gen2Before = GC.CollectionCount(2);
        for (int i = 0; i < 10_000; i++)
        {
            _ = singleList.ToMssqlParamsInsert();
            _ = singleList.ToMySqlParamsInsert();
            _ = singleList.ToCassandraParamsInsert();
            _ = singleList.ToNeo4JParamsCreate();
            _ = singleList.ToClickHouseParamsUpdate();
        }
        int gen2After = GC.CollectionCount(2) - gen2Before;
        Assert.Equal(0, gen2After);
    }
}
