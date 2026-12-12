using System.Text;
using Common.Extensions.NpOn.CommonEnums.DatabaseEnums;

namespace MicroServices.Query.Definitions.NpOn.QueryConstant;

public class TblFldMasterQueryBuilder
{
    private readonly List<string> _conditions = new();
    private readonly Dictionary<string, object> _parameters = new();

    private const string BaseQuery = @"
        SELECT
            vw.tbl_id       AS tbl_id,
            vw.tbl_code     AS tbl_code,
            vw.query_desc   AS query_desc,
            vw.exec_func    AS exec_func,
            vw.query        AS query,
            vw.exec_type    AS exec_type,
            vw.service_name AS service_name,
            vw.db_type      AS db_type,
            vw.access_mode  AS access_mode,
            vw.fld_id       AS fld_id,
            vw.order_sort   AS order_sort,
            vw.field_name   AS field_name,
            vw.field_type   AS field_type,
            vw.field_type_string AS field_type_string
        FROM vw_query_master vw ";

    public TblFldMasterQueryBuilder WhereExecFunc(string execFunc)
    {
        _conditions.Add("vw.exec_func = @execFunc");
        _parameters["@execFunc"] = execFunc;
        return this;
    }

    public TblFldMasterQueryBuilder WhereCode(string code)
    {
        _conditions.Add("vw.tbl_code = @code");
        _parameters["@code"] = code;
        return this;
    }

    public TblFldMasterQueryBuilder WhereDbType(EDb dbType)
    {
        _conditions.Add("vw.db_type = @db_type");
        _parameters["@db_type"] = (int)dbType;
        return this;
    }

    public TblFldMasterQueryBuilder WhereTblMasterId(string id)
    {
        _conditions.Add("vw.tbl_id = @id");
        _parameters["@id"] = id;
        return this;
    }

    public (string Query, Dictionary<string, object> Parameters) Build()
    {
        var queryBuilder = new StringBuilder(BaseQuery);

        if (_conditions.Count > 0)
        {
            queryBuilder.Append(" WHERE ");
            queryBuilder.Append(string.Join(" AND ", _conditions));
        }

        queryBuilder.Append(" ORDER BY vw.order_sort");

        return (queryBuilder.ToString(), _parameters);
    }
}
