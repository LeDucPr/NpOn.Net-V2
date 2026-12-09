using System.Data;
using System.Data.Common;
using System.Reflection;
using Cassandra;
using ClickHouse.Client.ADO;
using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonInternalCache.ObjectPoolings;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Extensions.NpOn.ICommonDb.Transactions;
using Common.Infrastructures.NpOn.CassandraExtCm.Connections;
using Common.Infrastructures.NpOn.ClickHouseExtCm.Connections;
using Common.Infrastructures.NpOn.ElasticSearchExtCm.Connections;
using Common.Infrastructures.NpOn.MongoDbExtCm.Connections;
using Common.Infrastructures.NpOn.MssqlExtCm.Connections;
using Common.Infrastructures.NpOn.MySqlExtCm.Connections;
using Common.Infrastructures.NpOn.Neo4JExtCm.Connections;
using MySqlConnector;

namespace NpOn.Core.Tests;

[CollectionDefinition("UnobservedTaskIsolation", DisableParallelization = true)]
public sealed class UnobservedTaskIsolationCollection;

[Collection("DriverGcBenchmarks")]
public class DriverErrorMaskingTests
{
    [Fact]
    public void NpOnWrapperResult_ExposesErrorMessageAndLastException_AndClearsOnSuccess()
    {
        var result = new NpOnWrapperResult();
        var originalEx = new InvalidOperationException("duplicate key violates constraint");

        result.SetFail(originalEx);
        Assert.False(result.Status);
        Assert.Equal("duplicate key violates constraint", result.ErrorMessage);
        Assert.Same(originalEx, result.LastException);

        result.SetSuccess();
        Assert.True(result.Status);
        Assert.Null(result.ErrorMessage);
        Assert.Null(result.LastException);
    }

    [Fact]
    public async Task ClickHouseDriver_ExecuteAndBulkInsert_OperationalErrorsReturnFailResultInsteadOfObjectDisposedException()
    {
        var option = new ClickHouseConnectOption().SetConnectionString("Host=127.0.0.1;Port=1;Database=default;");
        var driver = new TestableClickHouseDriver(option, new ObjectPoolStore());
        driver.AttachClosedConnection(new ClickHouseConnection("Host=127.0.0.1;Port=1;Database=default;"));

        var execResult = await driver.InvokeExecuteReaderAsync("SELECT 1");
        Assert.False(execResult.Status);
        var wrappedExec = Assert.IsAssignableFrom<NpOnWrapperResult>(execResult);
        Assert.NotNull(wrappedExec.LastException);
        Assert.IsNotType<ObjectDisposedException>(wrappedExec.LastException);
        Assert.False(string.IsNullOrWhiteSpace(wrappedExec.ErrorMessage));

        var bulkResult = await driver.BulkInsertAsync("test_tbl", ["id"], [[1]]);
        Assert.False(bulkResult.Status);
        var wrappedBulk = Assert.IsAssignableFrom<NpOnWrapperResult>(bulkResult);
        Assert.NotNull(wrappedBulk.LastException);
        Assert.IsNotType<ObjectDisposedException>(wrappedBulk.LastException);
    }

    [Fact]
    public async Task MssqlDriver_ExecuteReaderInternal_NonConnectionExceptionReturnsFailResultInsteadOfObjectDisposedException()
    {
        var option = new MssqlConnectOption().SetConnectionString("Server=127.0.0.1,1;Database=master;");
        var driver = new TestableMssqlDriver(option, new ObjectPoolStore());

        // Pass a non-null fake transaction to enter the try block directly without opening a live socket.
        var ex = await Record.ExceptionAsync(async () =>
        {
            var result = await driver.InvokeExecuteReaderWithTransactionAsync("SELECT 1", new FakeDbTransaction());
            Assert.False(result.Status);
            var wrapped = Assert.IsAssignableFrom<NpOnWrapperResult>(result);
            Assert.NotNull(wrapped.LastException);
            Assert.IsNotType<ObjectDisposedException>(wrapped.LastException);
        });

        Assert.Null(ex);
    }

    [Fact]
    public async Task MySqlDriver_ExecuteReaderInternal_NonConnectionExceptionReturnsFailResultInsteadOfObjectDisposedException()
    {
        var option = new MySqlConnectOption().SetConnectionString("Server=127.0.0.1;Port=1;Database=test;");
        var driver = new TestableMySqlDriver(option, new ObjectPoolStore());
        driver.AttachClosedConnection(new MySqlConnection("Server=127.0.0.1;Port=1;Database=test;"));

        var ex = await Record.ExceptionAsync(async () =>
        {
            var result = await driver.InvokeExecuteReaderAsync("SELECT * FROM missing_tbl");
            Assert.False(result.Status);
            var wrapped = Assert.IsAssignableFrom<NpOnWrapperResult>(result);
            Assert.NotNull(wrapped.LastException);
            Assert.IsNotType<ObjectDisposedException>(wrapped.LastException);
            Assert.False(string.IsNullOrWhiteSpace(wrapped.ErrorMessage));
        });

        Assert.Null(ex);
    }

    [Fact]
    public async Task CassandraDriver_Execute_TimeoutsAndOperationalErrorsReturnFailResult_WhileGenuineObjectDisposedIsPreserved()
    {
        var option = new CassandraConnectOption();
        option.SetConnectionString("Contact Points=127.0.0.1;Keyspace=test;");
        var driver = new TestableCassandraDriver(option, new ObjectPoolStore());
        var sessionProxy = DispatchProxy.Create<ISession, FakeCassandraSessionProxy>();
        var sessionState = (FakeCassandraSessionProxy)(object)sessionProxy;
        driver.SetSession(sessionProxy);

        // 1. ReadTimeoutException -> Fail result (NOT ObjectDisposedException)
        sessionState.NextException = new ReadTimeoutException(ConsistencyLevel.One, 0, 1, false);
        var readTimeoutResult = await driver.Execute(new SimpleTextCommand("SELECT * FROM t"));
        Assert.False(readTimeoutResult.Status);
        var wrappedRead = Assert.IsAssignableFrom<NpOnWrapperResult>(readTimeoutResult);
        Assert.IsType<ReadTimeoutException>(wrappedRead.LastException);

        // 2. WriteTimeoutException -> Fail result (NOT ObjectDisposedException)
        sessionState.NextException = new WriteTimeoutException(ConsistencyLevel.One, 0, 1, "SIMPLE");
        var writeTimeoutResult = await driver.Execute(new SimpleTextCommand("INSERT INTO t (id) VALUES (1)"));
        Assert.False(writeTimeoutResult.Status);
        var wrappedWrite = Assert.IsAssignableFrom<NpOnWrapperResult>(writeTimeoutResult);
        Assert.IsType<WriteTimeoutException>(wrappedWrite.LastException);

        // 3. Generic operational exception -> Fail result (NOT ObjectDisposedException)
        sessionState.NextException = new ArgumentException("Invalid CQL bind parameter");
        var genericResult = await driver.Execute(new SimpleTextCommand("SELECT * FROM t"));
        Assert.False(genericResult.Status);
        var wrappedGeneric = Assert.IsAssignableFrom<NpOnWrapperResult>(genericResult);
        Assert.Equal("Invalid CQL bind parameter", wrappedGeneric.ErrorMessage);

        // 4. Genuine ObjectDisposedException -> Preserved and rethrown
        sessionState.NextException = new ObjectDisposedException("CassandraSession");
        await Assert.ThrowsAsync<ObjectDisposedException>(() => driver.Execute(new SimpleTextCommand("SELECT * FROM t")));
    }

    [Fact]
    public async Task ElasticSearchDriver_ConnectFailure_And_Execute_ShouldSurfaceRealExceptionInsteadOfObjectDisposedException()
    {
        var option = new ElasticSearchConnectOption().SetConnectionString("http://127.0.0.1:1");
        await using var driver = new ElasticSearchDriver(option);

        var connectEx = await Record.ExceptionAsync(() => driver.ConnectAsync(CancellationToken.None));
        Assert.NotNull(connectEx);
        Assert.NotNull(driver.LastConnectionException);
        Assert.False(driver.IsValidSession);

        var execResult = await driver.Execute(new SimpleTextCommand("GET _search"));
        Assert.False(execResult.Status);
        var wrapped = Assert.IsAssignableFrom<NpOnWrapperResult>(execResult);
        Assert.NotNull(wrapped.LastException);
        Assert.IsNotType<ObjectDisposedException>(wrapped.LastException);
    }

    [Fact]
    public async Task Neo4JDriver_ConnectFailure_And_Execute_ShouldSurfaceRealExceptionInsteadOfSwallowingOrObjectDisposedException()
    {
        var option = new Neo4JConnectOption().SetConnectionString("bolt://127.0.0.1:1");
        await using var driver = new Neo4JDriver(option);

        var connectEx = await Record.ExceptionAsync(() => driver.ConnectAsync(CancellationToken.None));
        Assert.NotNull(connectEx);
        Assert.NotNull(driver.LastConnectionException);
        Assert.False(driver.IsValidSession);

        var execResult = await driver.Execute(new SimpleTextCommand("RETURN 1"));
        Assert.False(execResult.Status);
        var wrapped = Assert.IsAssignableFrom<NpOnWrapperResult>(execResult);
        Assert.NotNull(wrapped.LastException);
        Assert.IsNotType<ObjectDisposedException>(wrapped.LastException);
    }

    [Fact]
    public async Task MongoDbDriver_ConnectFailure_ShouldRecordLastConnectionExceptionAndSurfaceInExecute()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int unobserved = 0;
        EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, args) =>
        {
            Interlocked.Increment(ref unobserved);
            args.SetObserved();
        };
        TaskScheduler.UnobservedTaskException += handler;
        try
        {
            var option = new MongoNpOnDbConnectOption();
            // Keep connectTimeoutMS >= 5000 so MongoDB.Driver 3.5.0 TcpStreamFactory does not abort
            // an in-flight Windows loopback Socket.ConnectAsync into an unobserved ValueTaskSourceAsTask,
            // while serverSelectionTimeoutMS=200 still fails ConnectAsync within ~200ms.
            option.SetConnectionString("mongodb://127.0.0.1:1/?serverSelectionTimeoutMS=200&connectTimeoutMS=5000");
            option.SetDatabaseName("np_on_test");
            await using (var driver = new MongoDbDriver(option))
            {
                var connectEx = await Record.ExceptionAsync(() => driver.ConnectAsync(CancellationToken.None));
                Assert.NotNull(connectEx);
                Assert.NotNull(driver.LastConnectionException);
                Assert.False(driver.IsValidSession);

                var execResult = await driver.Execute(new SimpleTextCommand("{}"));
                Assert.False(execResult.Status);
                var wrapped = Assert.IsAssignableFrom<NpOnWrapperResult>(execResult);
                Assert.Same(driver.LastConnectionException, wrapped.LastException);
            }

            await Task.Delay(200);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.Equal(0, unobserved);
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= handler;
        }
    }

    private sealed class TestableClickHouseDriver(INpOnConnectOption option, IObjectPoolStore? poolStore = null)
        : ClickHouseDriver(option, poolStore)
    {
        public override bool IsValidSession => Connection != null;

        public void AttachClosedConnection(ClickHouseConnection conn) => Connection = conn;

        public Task<INpOnWrapperResult> InvokeExecuteReaderAsync(string sql)
            => ExecuteReaderInternalAsync(sql, null);
    }

    private sealed class TestableMssqlDriver(INpOnConnectOption option, IObjectPoolStore? poolStore = null)
        : MssqlDriver(option, poolStore)
    {
        public Task<INpOnWrapperResult> InvokeExecuteReaderWithTransactionAsync(string sql, INpOnDbTransaction tx)
            => ExecuteReaderInternalAsync(sql, null, tx);
    }

    private sealed class TestableMySqlDriver(INpOnConnectOption option, IObjectPoolStore? poolStore = null)
        : MySqlDriver(option, poolStore)
    {
        public override bool IsValidSession => Connection != null;

        public void AttachClosedConnection(MySqlConnection conn) => Connection = conn;

        public Task<INpOnWrapperResult> InvokeExecuteReaderAsync(
            string sql,
            IEnumerable<INpOnDbCommandParam>? parameters = null)
            => ExecuteReaderInternalAsync(sql, parameters);
    }

    private sealed class TestableCassandraDriver(CassandraConnectOption option, IObjectPoolStore? poolStore = null)
        : CassandraDriver(option, poolStore)
    {
        public void SetSession(ISession session) => Session = session;
    }

    private sealed class FakeDbTransaction : INpOnDbTransaction
    {
        public DbTransaction DbTransaction => null!;
        public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RollbackAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class SimpleTextCommand(string commandText) : INpOnDbCommand
    {
        public bool IsValidCommandText => !string.IsNullOrWhiteSpace(commandText);
        public EDb DataBaseType => EDb.Cassandra;
        public EDbLanguage? DatabaseLanguage => EDbLanguage.Cql;
        public List<INpOnDbCommandParam>? Parameters => null;
        public bool IsFetchKeyInfo => false;
        public string CommandText => commandText;
    }

    public class FakeCassandraSessionProxy : DispatchProxy
    {
        public Exception? NextException { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod == null) return null;
            if (targetMethod.Name == "get_IsDisposed") return false;
            if (targetMethod.Name == "ExecuteAsync" && NextException != null)
            {
                return Task.FromException<RowSet>(NextException);
            }

            if (targetMethod.ReturnType == typeof(Task)) return Task.CompletedTask;
            if (targetMethod.ReturnType == typeof(ValueTask)) return ValueTask.CompletedTask;
            return targetMethod.ReturnType.IsValueType ? Activator.CreateInstance(targetMethod.ReturnType) : null;
        }
    }
}
