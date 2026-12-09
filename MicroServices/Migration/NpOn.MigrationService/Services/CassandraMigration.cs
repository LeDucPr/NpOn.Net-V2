using Common.Applications.NpOn.CommonApplication.Services;
using Common.Extensions.NpOn.BaseDbFactory.Transfers;
using Common.Extensions.NpOn.CommonDb.DbCommands;
using Common.Extensions.NpOn.CommonEnums;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonGrpcContract;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.Transfers;
using Common.Infrastructures.DbFactories.NpOn.CassandraFactory;
using Common.Infrastructures.DbFactories.NpOn.PostgresDbFactory;
using MicroServices.Migration.Service.NpOn.IMigrationService;

namespace MicroServices.Migration.Service.NpOn.MigrationService.Services;

public class CassandraMigration(
    IPostgresFactoryWrapper postgresFactoryWrapper,
    ICassandraFactoryWrapper cassandraFactoryWrapper,
    ILogger<CommonService> logger
) : CommonService(logger), ICassandraMigration
{
    private readonly ILogger<CommonService> _logger = logger;
    private const string PostgresDefaultColumnName = "ctid";
    private const int DefaultTransferPageSize = DataTransferOptions.DefaultPageSize;
    private const int MinimumRowCount = 0;

    public virtual async Task<CommonResponse> TransferTable()
    {
        return await CommonProcess(async response =>
        {
            string[] tableNames =
            [
                "acc_srv_account",
                "acc_srv_account_address",
                "acc_srv_account_login",
            ];

            var orchestrator = new UniversalDataTransferOrchestrator();
            long totalRowsWritten = MinimumRowCount;

            foreach (string tableName in tableNames)
            {
                string safeTableName = SqlIdentifierValidator.EnsureValidIdentifier(tableName, nameof(tableName));
                string sortColumn = SqlIdentifierValidator.EnsureValidIdentifier(
                    await GetBestSortColumn(safeTableName), nameof(sortColumn));

                var transferOptions = new DataTransferOptions
                {
                    SourceTable = safeTableName,
                    TargetTable = safeTableName,
                    SortColumn = sortColumn,
                    PageSize = DefaultTransferPageSize,
                    Action = ERepositoryAction.Merge
                };

                DataTransferReport report = await orchestrator.TransferAsync(
                    postgresFactoryWrapper,
                    cassandraFactoryWrapper,
                    transferOptions);

                if (!report.IsSuccess)
                {
                    response.TotalRow = (int)Math.Min(totalRowsWritten, int.MaxValue);
                    response.SetFail(report.ErrorMessage ?? $"Failed to transfer table '{safeTableName}'.");
                    return;
                }

                totalRowsWritten += report.TotalRowsWritten;

                _logger.LogInformation(
                    "Sync Done {TableName} -- Read={TotalRowsRead}, Written={TotalRowsWritten}, Batches={TotalBatches}, ElapsedMs={ElapsedMs}",
                    safeTableName,
                    report.TotalRowsRead,
                    report.TotalRowsWritten,
                    report.TotalBatches,
                    report.Elapsed.TotalMilliseconds);
            }

            response.TotalRow = (int)Math.Min(totalRowsWritten, int.MaxValue);
            response.SetSuccess();
        });
    }

    private async Task<string> GetBestSortColumn(string tableName)
    {
        string safeTableName = SqlIdentifierValidator.EnsureValidIdentifier(tableName, nameof(tableName));

        // Query tìm PK, nếu không có thì tìm Index, cuối cùng là lấy cột đầu tiên
        const string indexColumnKey = "column_name";
        const string metaQuery = @"
            SELECT column_name 
            FROM information_schema.key_column_usage 
            WHERE table_name = @tableName AND constraint_name LIKE '%pkey%'
            UNION ALL
            SELECT column_name 
            FROM information_schema.columns 
            WHERE table_name = @tableName 
            LIMIT 1";

        var result = await postgresFactoryWrapper.Execute(new NpOnDbExecuteCommand
        {
            CommandText = metaQuery,
            ExecType = EExecType.Query,
            Parameters = [new NpOnDbCommandParam("tableName", safeTableName)]
        });

        if (result is not INpOnTableWrapper tableWrapper ||
            tableWrapper.RowWrappers is not { Count: > MinimumRowCount })
            return PostgresDefaultColumnName;
        string? indexKey = tableWrapper.RowWrappers.First().Value?.GetRowWrapper()[indexColumnKey].ValueAsObject
            .AsDefaultString();
        return SqlIdentifierValidator.IsValidIdentifier(indexKey)
            ? indexKey!
            : PostgresDefaultColumnName; // 'ctid' là cột vật lý mặc định của Postgres nếu bảng không có gì cả
    }
}
