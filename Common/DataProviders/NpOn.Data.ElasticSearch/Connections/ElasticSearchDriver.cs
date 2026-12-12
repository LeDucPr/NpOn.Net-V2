using System.Text.Json;
using Common.Extensions.NpOn.CommonDb.Connections;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;
using Common.Extensions.NpOn.CommonMode;
using Common.Extensions.NpOn.ICommonDb.Connections;
using Common.Extensions.NpOn.ICommonDb.DbCommands;
using Common.Extensions.NpOn.ICommonDb.DbResults;
using Common.Infrastructures.NpOn.ElasticSearchExtCm.Commands;
using Common.Infrastructures.NpOn.ElasticSearchExtCm.Results;
using Elastic.Clients.Elasticsearch;
using Elastic.Transport;

namespace Common.Infrastructures.NpOn.ElasticSearchExtCm.Connections;

public class ElasticSearchDriver : NpOnDbDriver
{
    private ElasticsearchClient? _client;
    public override string Name { get; set; } = "ElasticSearch";
    public override string Version { get; set; } = "Unknown";
    public Exception? LastConnectionException { get; private set; }

    // Valid if we instantiated client since Elastic pooling is internal
    public override bool IsValidSession => _client != null;
    public override EDbPoolStrategy? PreferredPoolStrategy => EDbPoolStrategy.MultiplexedSingleton;

    public ElasticSearchDriver(INpOnConnectOption option) : base(option)
    {
    }

    public override async Task ConnectAsync(CancellationToken cancellationToken)
    {
        if (IsValidSession) return;

        var connectionString = Option.ConnectionString;
        if (string.IsNullOrWhiteSpace(connectionString)) return;

        // Split multiple endpoints if comma/semicolon separated
        var uris = connectionString
            .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(u => u.Trim())
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Select(u => new Uri(u))
            .ToArray();

        if (uris.Length == 0) return;

        ElasticsearchClientSettings settings;
        if (uris.Length > 1)
        {
            var pool = new StaticNodePool(uris);
            settings = new ElasticsearchClientSettings(pool);
        }
        else
            settings = new ElasticsearchClientSettings(uris[0]);

        // Apply credentials if any from Option or connection string logic here.
        // We assume standard setup for now.
        var client = new ElasticsearchClient(settings);

        LastConnectionException = null;
        try
        {
            var ping = await client.PingAsync(cancellationToken).ConfigureAwait(false);
            if (ping.IsValidResponse)
            {
                Name = "ElasticSearch Pool";
                _client = client;
            }
            else
            {
                _client = null;
                LastConnectionException = ping.ApiCallDetails?.OriginalException
                    ?? new InvalidOperationException(ping.DebugInformation ?? "ElasticSearch ping failed.");
                throw LastConnectionException;
            }
        }
        catch (Exception ex)
        {
            LastConnectionException = ex;
            _client = null;
            throw;
        }
    }

    public override Task DisconnectAsync()
    {
        Interlocked.Exchange(ref _client, null); // ElasticsearchClient internally manages connection pool. Dropping reference.
        return Task.CompletedTask;
    }

    public override async Task<INpOnWrapperResult> Execute(IBaseNpOnDbCommand? command)
    {
        if (!IsValidSession || _client == null)
        {
            return LastConnectionException != null
                ? new ElasticSearchValueWrapper(new ElasticSearchValueContainer(false)).SetFail(LastConnectionException)
                : new ElasticSearchValueWrapper(new ElasticSearchValueContainer(false)).SetFail(EDbError.Connection);
        }

        if (command is not ElasticSearchDbCommand esCommand)
        {
            return new ElasticSearchValueWrapper(new ElasticSearchValueContainer(false)).SetFail(
                EDbError.CommandNotSupported);
        }

        try
        {
            switch (esCommand.CommandType)
            {
                case EElasticSearchCommand.Index:
                    if (esCommand.Document == null)
                        throw new ArgumentNullException(nameof(esCommand.Document));
                    var indexRes = await _client.IndexAsync(esCommand.Document,
                        idx =>
                        {
                            idx.Index(esCommand.IndexName);
                            if (!string.IsNullOrWhiteSpace(esCommand.Id))
                                idx.Id(esCommand.Id);
                            if (esCommand.RefreshOnWrite)
                                idx.Refresh(Refresh.WaitFor);
                        });
                    var indexContainer = new ElasticSearchValueContainer(indexRes.IsValidResponse,
                        NetJsonMode.ToJson(indexRes.Id));
                    MapMetadata(indexContainer, indexRes);
                    return BuildWrapper(indexContainer, indexRes.ApiCallDetails, indexRes.DebugInformation);

                case EElasticSearchCommand.Update:
                    if (string.IsNullOrWhiteSpace(esCommand.Id))
                        throw new ArgumentNullException(nameof(esCommand.Id));
                    if (esCommand.Document == null)
                        throw new ArgumentNullException(nameof(esCommand.Document));
                    var updateRes = await _client.UpdateAsync<object, object>(
                        esCommand.IndexName,
                        esCommand.Id,
                        u =>
                        {
                            u.Doc(esCommand.Document);
                            u.DocAsUpsert(esCommand.DocAsUpsert);
                            if (esCommand.RefreshOnWrite)
                                u.Refresh(Refresh.WaitFor);
                        });
                    var updateContainer = new ElasticSearchValueContainer(updateRes.IsValidResponse,
                        NetJsonMode.ToJson(updateRes.Id));
                    MapMetadata(updateContainer, updateRes);
                    return BuildWrapper(updateContainer, updateRes.ApiCallDetails, updateRes.DebugInformation);

                case EElasticSearchCommand.Get:
                    if (string.IsNullOrWhiteSpace(esCommand.Id))
                        throw new ArgumentNullException(nameof(esCommand.Id));
                    var getRes = await _client.GetAsync<object>(esCommand.Id, idx => idx.Index(esCommand.IndexName));
                    bool getFound = getRes.IsValidResponse && getRes.Found;
                    var getContainer = new ElasticSearchValueContainer(
                        getFound,
                        getFound ? NetJsonMode.ToJson(getRes.Source) : null,
                        getFound ? getRes.Source : null)
                    {
                        IsNotFound = !getFound && getRes.ApiCallDetails?.HttpStatusCode == 404
                    };
                    MapMetadata(getContainer, getRes);
                    return BuildWrapper(getContainer, getRes.ApiCallDetails, getRes.DebugInformation);

                case EElasticSearchCommand.Delete:
                    if (string.IsNullOrWhiteSpace(esCommand.Id))
                        throw new ArgumentNullException(nameof(esCommand.Id));
                    var delRes = await _client.DeleteAsync<object>(esCommand.Id, d =>
                    {
                        d.Index(esCommand.IndexName);
                        if (esCommand.RefreshOnWrite)
                            d.Refresh(Refresh.WaitFor);
                    });
                    var delContainer = new ElasticSearchValueContainer(
                        delRes.IsValidResponse || delRes.ApiCallDetails?.HttpStatusCode == 404);
                    MapMetadata(delContainer, delRes);
                    return BuildWrapper(delContainer, delRes.ApiCallDetails, delRes.DebugInformation);

                case EElasticSearchCommand.Search:
                    if (esCommand.Query is Action<SearchRequestDescriptor<object>> queryAction)
                    {
                        var searchObjRes = await _client.SearchAsync(esCommand.IndexName, queryAction);
                        var searchObjContainer = new ElasticSearchValueContainer(searchObjRes.IsValidResponse,
                            NetJsonMode.ToJson(searchObjRes.Documents), searchObjRes.Documents);
                        MapMetadata(searchObjContainer, searchObjRes);
                        return BuildWrapper(searchObjContainer, searchObjRes.ApiCallDetails, searchObjRes.DebugInformation);
                    }

                    if (esCommand.Query is string stringQuery)
                    {
                        if (stringQuery.AsSpan().TrimStart().StartsWith("{"))
                        {
                            var rawSearchRes = await _client.Transport.RequestAsync<StringResponse>(
                                Elastic.Transport.HttpMethod.POST,
                                $"/{Uri.EscapeDataString(esCommand.IndexName)}/_search",
                                PostData.String(stringQuery));
                            bool isOk = (rawSearchRes.ApiCallDetails?.HasSuccessfulStatusCode ?? false)
                                        && rawSearchRes.ApiCallDetails?.OriginalException == null;
                            List<object> docs = isOk ? ExtractSearchSources(rawSearchRes.Body) : [];
                            var rawContainer = new ElasticSearchValueContainer(
                                isOk,
                                isOk ? JsonSerializer.Serialize(docs) : rawSearchRes.Body,
                                docs);
                            return BuildWrapper(rawContainer, rawSearchRes.ApiCallDetails, body: rawSearchRes.Body);
                        }

                        var searchStrRes = await _client.SearchAsync<object>(s =>
                            s.Indices(esCommand.IndexName).Query(q => q.QueryString(qs => qs.Query(stringQuery))));
                        var searchStrContainer = new ElasticSearchValueContainer(searchStrRes.IsValidResponse,
                            NetJsonMode.ToJson(searchStrRes.Documents), searchStrRes.Documents);
                        MapMetadata(searchStrContainer, searchStrRes);
                        return BuildWrapper(searchStrContainer, searchStrRes.ApiCallDetails, searchStrRes.DebugInformation);
                    }

                    return new ElasticSearchValueWrapper(new ElasticSearchValueContainer(false)).SetFail(
                        "Invalid Search Query type");

                case EElasticSearchCommand.IndexMany:
                    if (esCommand.Documents == null) throw new ArgumentNullException(nameof(esCommand.Documents));
                    var bulkRes =
                        await _client.BulkAsync(b =>
                        {
                            b.Index(esCommand.IndexName).IndexMany(esCommand.Documents);
                            if (esCommand.RefreshOnWrite)
                                b.Refresh(Refresh.WaitFor);
                        });
                    var bulkContainer = new ElasticSearchValueContainer(bulkRes.IsValidResponse);
                    MapMetadata(bulkContainer, bulkRes);
                    return BuildWrapper(bulkContainer, bulkRes.ApiCallDetails, bulkRes.DebugInformation);

                case EElasticSearchCommand.GetMany:
                    if (esCommand.Ids == null || esCommand.Ids.Length == 0)
                    {
                        return new ElasticSearchValueWrapper(
                            new ElasticSearchValueContainer(true, "[]", Array.Empty<object>()));
                    }
                    var getManyRes = await _client.SearchAsync<object>(s => s
                        .Indices(esCommand.IndexName)
                        .Size(Math.Max(esCommand.Ids.Length, 100))
                        .Query(q => q.Ids(i => i.Values(esCommand.Ids))));
                    var getManyContainer = new ElasticSearchValueContainer(getManyRes.IsValidResponse,
                        NetJsonMode.ToJson(getManyRes.Documents), getManyRes.Documents);
                    MapMetadata(getManyContainer, getManyRes);
                    return BuildWrapper(getManyContainer, getManyRes.ApiCallDetails, getManyRes.DebugInformation);

                case EElasticSearchCommand.DeleteMany:
                    if (esCommand.Ids == null || esCommand.Ids.Length == 0)
                    {
                        return new ElasticSearchValueWrapper(new ElasticSearchValueContainer(true));
                    }
                    var delManyRes = await _client.BulkAsync(b =>
                    {
                        b.Index(esCommand.IndexName).DeleteMany(esCommand.Ids.Select(x => (Id)x));
                        if (esCommand.RefreshOnWrite)
                            b.Refresh(Refresh.WaitFor);
                    });
                    var delManyContainer = new ElasticSearchValueContainer(delManyRes.IsValidResponse);
                    MapMetadata(delManyContainer, delManyRes);
                    return BuildWrapper(delManyContainer, delManyRes.ApiCallDetails, delManyRes.DebugInformation);

                case EElasticSearchCommand.DeleteByQuery:
                    string deleteQueryBody = esCommand.Query as string ?? "{\"query\":{\"match_all\":{}}}";
                    string refreshQueryParam = esCommand.RefreshOnWrite ? "?refresh=true" : string.Empty;
                    var delByQueryRes = await _client.Transport.RequestAsync<StringResponse>(
                        Elastic.Transport.HttpMethod.POST,
                        $"/{Uri.EscapeDataString(esCommand.IndexName)}/_delete_by_query{refreshQueryParam}",
                        PostData.String(deleteQueryBody));
                    bool delByQueryOk = (delByQueryRes.ApiCallDetails?.HasSuccessfulStatusCode ?? false)
                                        && delByQueryRes.ApiCallDetails?.OriginalException == null;
                    var delByQueryContainer = new ElasticSearchValueContainer(delByQueryOk, delByQueryRes.Body);
                    return BuildWrapper(delByQueryContainer, delByQueryRes.ApiCallDetails, body: delByQueryRes.Body);

                default:
                    return new ElasticSearchValueWrapper(new ElasticSearchValueContainer(false)).SetFail(
                        EDbError.CommandNotSupported);
            }
        }
        catch (Exception ex)when
            (ex is
                 TransportException or // Base transport error
                 UnexpectedTransportException or // Lỗi bất ngờ trong transport layer
                 PipelineException or // Pipeline gãy (selector không tìm được node)
                 // ── HTTP / TCP / IO tầng thấp ──
                 HttpRequestException or // HTTP fail (TLS, proxy, DNS)
                 System.Net.Sockets.SocketException or // TCP reset, connection refused
                 IOException or // Stream gãy giữa chừng
                 TaskCanceledException or // HttpClient timeout
                 TimeoutException or
                 OperationCanceledException) // CancellationToken triggered
        {
            throw;
            // return new ElasticSearchValueWrapper(
            //     new ElasticSearchValueContainer(false)).SetFail(ex);
        }
        catch (ObjectDisposedException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new ElasticSearchValueWrapper(
                new ElasticSearchValueContainer(false)).SetFail(ex);
        }
        finally
        {
            ResetSessionTimeout();
        }
    }

    private static ElasticSearchValueWrapper BuildWrapper(
        ElasticSearchValueContainer container,
        ApiCallDetails? apiCallDetails,
        string? debugInformation = null,
        string? body = null)
    {
        var wrapper = new ElasticSearchValueWrapper(container);
        if (container.Status || container.IsNotFound)
            return wrapper;

        if (apiCallDetails?.OriginalException is Exception originalEx)
        {
            wrapper.SetFail(originalEx);
            return wrapper;
        }

        string? detail = !string.IsNullOrWhiteSpace(body)
            ? body
            : !string.IsNullOrWhiteSpace(debugInformation)
                ? debugInformation
                : apiCallDetails?.DebugInformation;

        if (!string.IsNullOrWhiteSpace(detail))
        {
            string prefix = apiCallDetails?.HttpStatusCode is int code
                ? $"ElasticSearch HTTP {code}: "
                : string.Empty;
            wrapper.SetFail(string.Concat(prefix, detail));
        }

        return wrapper;
    }

    private static void MapMetadata(ElasticSearchValueContainer container, object? elasticResponse)
    {
        if (elasticResponse == null) return;

        try
        {
            var type = elasticResponse.GetType();

            var tookProp = type.GetProperty(nameof(ElasticSearchValueContainer.Took));
            if (tookProp != null)
            {
                var tookVal = tookProp.GetValue(elasticResponse);
                if (tookVal is long tookL) container.Took = tookL;
            }

            var shardsProp = type.GetProperty(nameof(ElasticSearchValueContainer.Shards));
            if (shardsProp == null)
                return;
            var sourceShards = shardsProp.GetValue(elasticResponse);
            if (sourceShards == null)
                return;
            var shardType = sourceShards.GetType();
            var total = (int?)shardType.GetProperty(nameof(ElasticSearchValueShardStatistics.Total))
                ?.GetValue(sourceShards) ?? 0;
            var successful = (int?)shardType.GetProperty(nameof(ElasticSearchValueShardStatistics.Successful))
                ?.GetValue(sourceShards) ?? 0;
            var failed = (int?)shardType.GetProperty(nameof(ElasticSearchValueShardStatistics.Failed))
                ?.GetValue(sourceShards) ?? 0;
            var skipped = (int?)shardType.GetProperty(nameof(ElasticSearchValueShardStatistics.Skipped))
                ?.GetValue(sourceShards) ?? 0;

            container.Shards = new ElasticSearchValueShardStatistics
            {
                Total = total,
                Successful = successful,
                Failed = failed,
                Skipped = skipped
            };
        }
        catch
        {
            // ignored
        }
    }

    private static List<object> ExtractSearchSources(string? responseBody)
    {
        var docs = new List<object>();
        if (string.IsNullOrWhiteSpace(responseBody))
            return docs;

        try
        {
            using var doc = JsonDocument.Parse(responseBody);
            if (doc.RootElement.TryGetProperty("hits", out JsonElement hitsObj)
                && hitsObj.TryGetProperty("hits", out JsonElement hitsArr)
                && hitsArr.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement hit in hitsArr.EnumerateArray())
                {
                    if (hit.TryGetProperty("_source", out JsonElement src) && src.ValueKind == JsonValueKind.Object)
                    {
                        docs.Add(src.Clone());
                    }
                }
            }
        }
        catch
        {
            // Return empty on malformed ES response
        }

        return docs;
    }
}