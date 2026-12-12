-- Seed all 32 Account operations for EDb.ElasticSearch (7)
BEGIN;

-- 1. account_insert (db_type=7, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0001-7007-8000-000000000000'::uuid,
    'account_insert',
    'Insert new account record',
    NULL,
    $sql${"op":"index","index":"acc_srv_account","id":"@id","refresh":true,"document":{"id":"@id","username":"@username","password":"@password","full_name":"@full_name","phone_number":"@phone_number","avatar_url":"@avatar_url","permission":"@permission","email":"@email","status":"@status","created_at":"@created_at","updated_at":"@updated_at"}}$sql$,
    1,
    'AccountService.AuthenticationService',
    7,
    3
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_insert' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0001-7007-8001-000000000001'::uuid, 'Parameter @id', 'id', 9, 'DbType.Guid', 0),
    ('01960000-0001-7007-8001-000000000002'::uuid, 'Parameter @username', 'username', 16, 'DbType.String', 1),
    ('01960000-0001-7007-8001-000000000003'::uuid, 'Parameter @password', 'password', 16, 'DbType.String', 2),
    ('01960000-0001-7007-8001-000000000004'::uuid, 'Parameter @full_name', 'full_name', 16, 'DbType.String', 3),
    ('01960000-0001-7007-8001-000000000005'::uuid, 'Parameter @phone_number', 'phone_number', 16, 'DbType.String', 4),
    ('01960000-0001-7007-8001-000000000006'::uuid, 'Parameter @avatar_url', 'avatar_url', 16, 'DbType.String', 5),
    ('01960000-0001-7007-8001-000000000007'::uuid, 'Parameter @permission', 'permission', 11, 'DbType.Int32', 6),
    ('01960000-0001-7007-8001-000000000008'::uuid, 'Parameter @email', 'email', 16, 'DbType.String', 7),
    ('01960000-0001-7007-8001-000000000009'::uuid, 'Parameter @status', 'status', 11, 'DbType.Int32', 8),
    ('01960000-0001-7007-8001-00000000000a'::uuid, 'Parameter @created_at', 'created_at', 27, 'DbType.DateTimeOffset', 9),
    ('01960000-0001-7007-8001-00000000000b'::uuid, 'Parameter @updated_at', 'updated_at', 27, 'DbType.DateTimeOffset', 10)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_insert' AND t.db_type = 7;

-- 2. account_get_by_id (db_type=7, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0002-7007-8000-000000000000'::uuid,
    'account_get_by_id',
    'Get account by primary id',
    NULL,
    $sql${"op":"get","index":"acc_srv_account","id":"@id"}$sql$,
    1,
    'AccountService.AuthenService',
    7,
    2
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_id' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0002-7007-8001-000000000001'::uuid, 'Parameter @id', 'id', 9, 'DbType.Guid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_id' AND t.db_type = 7;

-- 3. account_get_by_ids (db_type=7, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0003-7007-8000-000000000000'::uuid,
    'account_get_by_ids',
    'Get accounts by list of ids',
    NULL,
    $sql${"op":"getMany","index":"acc_srv_account","ids":"@ids"}$sql$,
    1,
    'AccountService.AuthenService',
    7,
    2
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_ids' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0003-7007-8001-000000000001'::uuid, 'Parameter @ids', 'ids', 13, 'DbType.Object', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_ids' AND t.db_type = 7;

-- 4. account_get_by_username_or_phone_number_or_email (db_type=7, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0004-7007-8000-000000000000'::uuid,
    'account_get_by_username_or_phone_number_or_email',
    'Get accounts matching username, phone_number, or email',
    NULL,
    $sql${"op":"search","index":"acc_srv_account","query":{"bool":{"should":[{"term":{"username.keyword":"@username"}},{"term":{"phone_number.keyword":"@phone_number"}},{"term":{"email.keyword":"@email"}}],"minimum_should_match":1}}}$sql$,
    1,
    'AccountService.AuthenService',
    7,
    2
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_username_or_phone_number_or_email' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0004-7007-8001-000000000001'::uuid, 'Parameter @username', 'username', 16, 'DbType.String', 0),
    ('01960000-0004-7007-8001-000000000002'::uuid, 'Parameter @phone_number', 'phone_number', 16, 'DbType.String', 1),
    ('01960000-0004-7007-8001-000000000003'::uuid, 'Parameter @email', 'email', 16, 'DbType.String', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_username_or_phone_number_or_email' AND t.db_type = 7;

-- 5. account_get_by_username_and_password (db_type=7, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0005-7007-8000-000000000000'::uuid,
    'account_get_by_username_and_password',
    'Authenticate account by username/phone and password',
    NULL,
    $sql${"op":"search","index":"acc_srv_account","query":{"bool":{"must":[{"bool":{"should":[{"term":{"username.keyword":"@username"}},{"term":{"phone_number.keyword":"@username"}}],"minimum_should_match":1}},{"term":{"password.keyword":"@password"}}]}}}$sql$,
    1,
    'AccountService.AuthenService',
    7,
    2
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_username_and_password' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0005-7007-8001-000000000001'::uuid, 'Parameter @username', 'username', 16, 'DbType.String', 0),
    ('01960000-0005-7007-8001-000000000002'::uuid, 'Parameter @password', 'password', 16, 'DbType.String', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_username_and_password' AND t.db_type = 7;

-- 6. account_update_status (db_type=7, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0006-7007-8000-000000000000'::uuid,
    'account_update_status',
    'Update account status',
    NULL,
    $sql${"op":"update","index":"acc_srv_account","id":"@id","refresh":true,"document":{"status":"@status","updated_at":"@updated_at"}}$sql$,
    1,
    'AccountService.AccountService',
    7,
    3
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_update_status' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0006-7007-8001-000000000001'::uuid, 'Parameter @id', 'id', 9, 'DbType.Guid', 0),
    ('01960000-0006-7007-8001-000000000002'::uuid, 'Parameter @status', 'status', 11, 'DbType.Int32', 1),
    ('01960000-0006-7007-8001-000000000003'::uuid, 'Parameter @updated_at', 'updated_at', 27, 'DbType.DateTimeOffset', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_update_status' AND t.db_type = 7;

-- 7. account_update_password (db_type=7, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0007-7007-8000-000000000000'::uuid,
    'account_update_password',
    'Update account password',
    NULL,
    $sql${"op":"update","index":"acc_srv_account","id":"@id","refresh":true,"document":{"password":"@password","updated_at":"@updated_at"}}$sql$,
    1,
    'AccountService.AccountService',
    7,
    3
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_update_password' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0007-7007-8001-000000000001'::uuid, 'Parameter @id', 'id', 9, 'DbType.Guid', 0),
    ('01960000-0007-7007-8001-000000000002'::uuid, 'Parameter @password', 'password', 16, 'DbType.String', 1),
    ('01960000-0007-7007-8001-000000000003'::uuid, 'Parameter @updated_at', 'updated_at', 27, 'DbType.DateTimeOffset', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_update_password' AND t.db_type = 7;

-- 8. account_search (db_type=7, access_mode=1)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0008-7007-8000-000000000000'::uuid,
    'account_search',
    'Search active accounts with keyword, permissions, and paging',
    NULL,
    $sql${"op":"search","index":"acc_srv_account","query":{"bool":{"must_not":[{"term":{"status":0}}]}},"size":"@page_size","from":"@page_index","sort":[{"created_at":{"order":"asc"}}]}$sql$,
    1,
    'AccountService.AccountService',
    7,
    1
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_search' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0008-7007-8001-000000000001'::uuid, 'Parameter @keyword', 'keyword', 16, 'DbType.String', 0),
    ('01960000-0008-7007-8001-000000000002'::uuid, 'Parameter @permissions', 'permissions', 13, 'DbType.Object', 1),
    ('01960000-0008-7007-8001-000000000003'::uuid, 'Parameter @page_size', 'page_size', 11, 'DbType.Int32', 2),
    ('01960000-0008-7007-8001-000000000004'::uuid, 'Parameter @page_index', 'page_index', 11, 'DbType.Int32', 3)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_search' AND t.db_type = 7;

-- 9. account_info_upsert (db_type=7, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0009-7007-8000-000000000000'::uuid,
    'account_info_upsert',
    'Upsert account profile info',
    NULL,
    $sql${"op":"index","index":"acc_srv_account_info","id":"@id","refresh":true,"document":{"id":"@id","acc_srv_account_id":"@acc_srv_account_id","full_name":"@full_name","date_of_birth":"@date_of_birth","gender":"@gender","occupation":"@occupation","marital_status":"@marital_status","bio":"@bio","website":"@website","social_links":"@social_links","identification_number":"@identification_number","passport_number":"@passport_number","tax_code":"@tax_code","company_name":"@company_name","company_address":"@company_address","status":"@status","current_lang_code":"@current_lang_code","created_at":"@created_at","updated_at":"@updated_at"}}$sql$,
    1,
    'AccountService.AccountInfoService',
    7,
    3
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_upsert' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0009-7007-8001-000000000001'::uuid, 'Parameter @id', 'id', 9, 'DbType.Guid', 0),
    ('01960000-0009-7007-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 9, 'DbType.Guid', 1),
    ('01960000-0009-7007-8001-000000000003'::uuid, 'Parameter @full_name', 'full_name', 16, 'DbType.String', 2),
    ('01960000-0009-7007-8001-000000000004'::uuid, 'Parameter @date_of_birth', 'date_of_birth', 5, 'DbType.Date', 3),
    ('01960000-0009-7007-8001-000000000005'::uuid, 'Parameter @gender', 'gender', 11, 'DbType.Int32', 4),
    ('01960000-0009-7007-8001-000000000006'::uuid, 'Parameter @occupation', 'occupation', 16, 'DbType.String', 5),
    ('01960000-0009-7007-8001-000000000007'::uuid, 'Parameter @marital_status', 'marital_status', 16, 'DbType.String', 6),
    ('01960000-0009-7007-8001-000000000008'::uuid, 'Parameter @bio', 'bio', 16, 'DbType.String', 7),
    ('01960000-0009-7007-8001-000000000009'::uuid, 'Parameter @website', 'website', 16, 'DbType.String', 8),
    ('01960000-0009-7007-8001-00000000000a'::uuid, 'Parameter @social_links', 'social_links', 16, 'DbType.String', 9),
    ('01960000-0009-7007-8001-00000000000b'::uuid, 'Parameter @identification_number', 'identification_number', 16, 'DbType.String', 10),
    ('01960000-0009-7007-8001-00000000000c'::uuid, 'Parameter @passport_number', 'passport_number', 16, 'DbType.String', 11),
    ('01960000-0009-7007-8001-00000000000d'::uuid, 'Parameter @tax_code', 'tax_code', 16, 'DbType.String', 12),
    ('01960000-0009-7007-8001-00000000000e'::uuid, 'Parameter @company_name', 'company_name', 16, 'DbType.String', 13),
    ('01960000-0009-7007-8001-00000000000f'::uuid, 'Parameter @company_address', 'company_address', 16, 'DbType.String', 14),
    ('01960000-0009-7007-8001-000000000010'::uuid, 'Parameter @status', 'status', 11, 'DbType.Int32', 15),
    ('01960000-0009-7007-8001-000000000011'::uuid, 'Parameter @current_lang_code', 'current_lang_code', 16, 'DbType.String', 16),
    ('01960000-0009-7007-8001-000000000012'::uuid, 'Parameter @created_at', 'created_at', 27, 'DbType.DateTimeOffset', 17),
    ('01960000-0009-7007-8001-000000000013'::uuid, 'Parameter @updated_at', 'updated_at', 27, 'DbType.DateTimeOffset', 18)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_upsert' AND t.db_type = 7;

-- 10. account_info_active_get_by_id (db_type=7, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000a-7007-8000-000000000000'::uuid,
    'account_info_active_get_by_id',
    'Get active account info by account id',
    NULL,
    $sql${"op":"search","index":"acc_srv_account_info","query":{"bool":{"must":[{"term":{"acc_srv_account_id.keyword":"@account_id"}},{"term":{"status":1}}]}}}$sql$,
    1,
    'AccountService.AuthenService',
    7,
    2
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_active_get_by_id' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000a-7007-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 9, 'DbType.Guid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_active_get_by_id' AND t.db_type = 7;

-- 11. account_info_active_get_by_ids (db_type=7, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000b-7007-8000-000000000000'::uuid,
    'account_info_active_get_by_ids',
    'Get active account info by account ids',
    NULL,
    $sql${"op":"search","index":"acc_srv_account_info","query":{"bool":{"must":[{"terms":{"acc_srv_account_id.keyword":"@account_ids"}},{"term":{"status":1}}]}}}$sql$,
    1,
    'HCare.AccountService.AuthenticationService',
    7,
    2
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_active_get_by_ids' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000b-7007-8001-000000000001'::uuid, 'Parameter @account_ids', 'account_ids', 13, 'DbType.Object', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_active_get_by_ids' AND t.db_type = 7;

-- 12. account_address_upsert (db_type=7, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000c-7007-8000-000000000000'::uuid,
    'account_address_upsert',
    'Upsert account address',
    NULL,
    $sql${"op":"index","index":"acc_srv_account_address","id":"@id","refresh":true,"document":{"id":"@id","acc_srv_account_id":"@acc_srv_account_id","country_id":"@country_id","province_id":"@province_id","district_id":"@district_id","ward_id":"@ward_id","address_line":"@address_line","address_type":"@address_type","province_code":"@province_code","created_at":"@created_at","updated_at":"@updated_at"}}$sql$,
    1,
    'AccountService.AccountInfoService',
    7,
    3
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_address_upsert' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000c-7007-8001-000000000001'::uuid, 'Parameter @id', 'id', 9, 'DbType.Guid', 0),
    ('01960000-000c-7007-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 9, 'DbType.Guid', 1),
    ('01960000-000c-7007-8001-000000000003'::uuid, 'Parameter @country_id', 'country_id', 9, 'DbType.Guid', 2),
    ('01960000-000c-7007-8001-000000000004'::uuid, 'Parameter @province_id', 'province_id', 9, 'DbType.Guid', 3),
    ('01960000-000c-7007-8001-000000000005'::uuid, 'Parameter @district_id', 'district_id', 9, 'DbType.Guid', 4),
    ('01960000-000c-7007-8001-000000000006'::uuid, 'Parameter @ward_id', 'ward_id', 9, 'DbType.Guid', 5),
    ('01960000-000c-7007-8001-000000000007'::uuid, 'Parameter @address_line', 'address_line', 16, 'DbType.String', 6),
    ('01960000-000c-7007-8001-000000000008'::uuid, 'Parameter @address_type', 'address_type', 11, 'DbType.Int32', 7),
    ('01960000-000c-7007-8001-000000000009'::uuid, 'Parameter @province_code', 'province_code', 16, 'DbType.String', 8),
    ('01960000-000c-7007-8001-00000000000a'::uuid, 'Parameter @created_at', 'created_at', 27, 'DbType.DateTimeOffset', 9),
    ('01960000-000c-7007-8001-00000000000b'::uuid, 'Parameter @updated_at', 'updated_at', 27, 'DbType.DateTimeOffset', 10)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_address_upsert' AND t.db_type = 7;

-- 13. account_addresses_get_by_ids (db_type=7, access_mode=1)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000d-7007-8000-000000000000'::uuid,
    'account_addresses_get_by_ids',
    'Get account addresses by address ids',
    NULL,
    $sql${"op":"getMany","index":"acc_srv_account_address","ids":"@ids"}$sql$,
    1,
    'HCare.AccountService.AccountInfoService',
    7,
    1
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_addresses_get_by_ids' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000d-7007-8001-000000000001'::uuid, 'Parameter @ids', 'ids', 13, 'DbType.Object', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_addresses_get_by_ids' AND t.db_type = 7;

-- 14. account_addresses_default_get_by_account_ids (db_type=7, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000e-7007-8000-000000000000'::uuid,
    'account_addresses_default_get_by_account_ids',
    'Get default addresses by account ids',
    NULL,
    $sql${"op":"search","index":"acc_srv_account_address","query":{"bool":{"must":[{"terms":{"acc_srv_account_id.keyword":"@account_ids"}},{"term":{"address_type":1}}]}}}$sql$,
    1,
    'HCare.AccountService.AuthenticationService',
    7,
    2
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_addresses_default_get_by_account_ids' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000e-7007-8001-000000000001'::uuid, 'Parameter @account_ids', 'account_ids', 13, 'DbType.Object', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_addresses_default_get_by_account_ids' AND t.db_type = 7;

-- 15. account_login_upsert (db_type=7, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000f-7007-8000-000000000000'::uuid,
    'account_login_upsert',
    'Upsert active login session',
    NULL,
    $sql${"op":"index","index":"acc_srv_account_login","id":"@id","refresh":true,"document":{"id":"@id","acc_srv_account_id":"@acc_srv_account_id","username":"@username","password":"@password","auth_type":"@auth_type","login_type":"@login_type","full_name":"@full_name","phone_number":"@phone_number","device_id":"@device_id","token":"@token","refresh_token":"@refresh_token","permission":"@permission","session_id":"@session_id","minute_expire":"@minute_expire","token_status":"@token_status","avatar_url":"@avatar_url","email":"@email","refresh_token_date":"@refresh_token_date","last_sync_date":"@last_sync_date","created_at":"@created_at","updated_at":"@updated_at"}}$sql$,
    1,
    'AccountService.AuthenService',
    7,
    3
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_upsert' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000f-7007-8001-000000000001'::uuid, 'Parameter @id', 'id', 9, 'DbType.Guid', 0),
    ('01960000-000f-7007-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 9, 'DbType.Guid', 1),
    ('01960000-000f-7007-8001-000000000003'::uuid, 'Parameter @username', 'username', 16, 'DbType.String', 2),
    ('01960000-000f-7007-8001-000000000004'::uuid, 'Parameter @password', 'password', 16, 'DbType.String', 3),
    ('01960000-000f-7007-8001-000000000005'::uuid, 'Parameter @auth_type', 'auth_type', 11, 'DbType.Int32', 4),
    ('01960000-000f-7007-8001-000000000006'::uuid, 'Parameter @login_type', 'login_type', 11, 'DbType.Int32', 5),
    ('01960000-000f-7007-8001-000000000007'::uuid, 'Parameter @full_name', 'full_name', 16, 'DbType.String', 6),
    ('01960000-000f-7007-8001-000000000008'::uuid, 'Parameter @phone_number', 'phone_number', 16, 'DbType.String', 7),
    ('01960000-000f-7007-8001-000000000009'::uuid, 'Parameter @device_id', 'device_id', 16, 'DbType.String', 8),
    ('01960000-000f-7007-8001-00000000000a'::uuid, 'Parameter @token', 'token', 16, 'DbType.String', 9),
    ('01960000-000f-7007-8001-00000000000b'::uuid, 'Parameter @refresh_token', 'refresh_token', 16, 'DbType.String', 10),
    ('01960000-000f-7007-8001-00000000000c'::uuid, 'Parameter @permission', 'permission', 11, 'DbType.Int32', 11),
    ('01960000-000f-7007-8001-00000000000d'::uuid, 'Parameter @session_id', 'session_id', 16, 'DbType.String', 12),
    ('01960000-000f-7007-8001-00000000000e'::uuid, 'Parameter @minute_expire', 'minute_expire', 11, 'DbType.Int32', 13),
    ('01960000-000f-7007-8001-00000000000f'::uuid, 'Parameter @token_status', 'token_status', 11, 'DbType.Int32', 14),
    ('01960000-000f-7007-8001-000000000010'::uuid, 'Parameter @avatar_url', 'avatar_url', 16, 'DbType.String', 15),
    ('01960000-000f-7007-8001-000000000011'::uuid, 'Parameter @email', 'email', 16, 'DbType.String', 16),
    ('01960000-000f-7007-8001-000000000012'::uuid, 'Parameter @refresh_token_date', 'refresh_token_date', 27, 'DbType.DateTimeOffset', 17),
    ('01960000-000f-7007-8001-000000000013'::uuid, 'Parameter @last_sync_date', 'last_sync_date', 27, 'DbType.DateTimeOffset', 18),
    ('01960000-000f-7007-8001-000000000014'::uuid, 'Parameter @created_at', 'created_at', 27, 'DbType.DateTimeOffset', 19),
    ('01960000-000f-7007-8001-000000000015'::uuid, 'Parameter @updated_at', 'updated_at', 27, 'DbType.DateTimeOffset', 20)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_upsert' AND t.db_type = 7;

-- 16. account_login_info_get_by_session_id (db_type=7, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0010-7007-8000-000000000000'::uuid,
    'account_login_info_get_by_session_id',
    'Get login session by session_id',
    NULL,
    $sql${"op":"search","index":"acc_srv_account_login","query":{"term":{"session_id.keyword":"@session_id"}}}$sql$,
    1,
    'AccountService.AuthenService',
    7,
    2
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_get_by_session_id' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0010-7007-8001-000000000001'::uuid, 'Parameter @session_id', 'session_id', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_info_get_by_session_id' AND t.db_type = 7;

-- 17. account_login_info_get_by_refresh_token (db_type=7, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0011-7007-8000-000000000000'::uuid,
    'account_login_info_get_by_refresh_token',
    'Get login session by refresh_token',
    NULL,
    $sql${"op":"search","index":"acc_srv_account_login","query":{"term":{"refresh_token.keyword":"@refresh_token"}}}$sql$,
    1,
    'AccountService.AuthenService',
    7,
    2
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_get_by_refresh_token' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0011-7007-8001-000000000001'::uuid, 'Parameter @refresh_token', 'refresh_token', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_info_get_by_refresh_token' AND t.db_type = 7;

-- 18. account_login_logout_by_session_id (db_type=7, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0012-7007-8000-000000000000'::uuid,
    'account_login_logout_by_session_id',
    'Invalidate login session by session_id',
    NULL,
    $sql${"op":"deleteByQuery","index":"acc_srv_account_login","refresh":true,"query":{"term":{"session_id.keyword":"@session_id"}}}$sql$,
    1,
    'AccountService.AuthenService',
    7,
    3
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_logout_by_session_id' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0012-7007-8001-000000000001'::uuid, 'Parameter @session_id', 'session_id', 16, 'DbType.String', 0),
    ('01960000-0012-7007-8001-000000000002'::uuid, 'Parameter @updated_at', 'updated_at', 27, 'DbType.DateTimeOffset', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_logout_by_session_id' AND t.db_type = 7;

-- 19. account_login_hist_insert (db_type=7, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0013-7007-8000-000000000000'::uuid,
    'account_login_hist_insert',
    'Insert login history record',
    NULL,
    $sql${"op":"index","index":"acc_srv_account_login_hist","id":"@id","refresh":true,"document":{"id":"@id","acc_srv_account_id":"@acc_srv_account_id","username":"@username","password":"@password","auth_type":"@auth_type","login_type":"@login_type","full_name":"@full_name","phone_number":"@phone_number","device_id":"@device_id","token":"@token","refresh_token":"@refresh_token","permission":"@permission","session_id":"@session_id","minute_expire":"@minute_expire","token_status":"@token_status","avatar_url":"@avatar_url","email":"@email","refresh_token_date":"@refresh_token_date","last_sync_date":"@last_sync_date","created_at":"@created_at","updated_at":"@updated_at"}}$sql$,
    1,
    'AccountService.AuthenService',
    7,
    3
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_hist_insert' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0013-7007-8001-000000000001'::uuid, 'Parameter @id', 'id', 9, 'DbType.Guid', 0),
    ('01960000-0013-7007-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 9, 'DbType.Guid', 1),
    ('01960000-0013-7007-8001-000000000003'::uuid, 'Parameter @username', 'username', 16, 'DbType.String', 2),
    ('01960000-0013-7007-8001-000000000004'::uuid, 'Parameter @password', 'password', 16, 'DbType.String', 3),
    ('01960000-0013-7007-8001-000000000005'::uuid, 'Parameter @auth_type', 'auth_type', 11, 'DbType.Int32', 4),
    ('01960000-0013-7007-8001-000000000006'::uuid, 'Parameter @login_type', 'login_type', 11, 'DbType.Int32', 5),
    ('01960000-0013-7007-8001-000000000007'::uuid, 'Parameter @full_name', 'full_name', 16, 'DbType.String', 6),
    ('01960000-0013-7007-8001-000000000008'::uuid, 'Parameter @phone_number', 'phone_number', 16, 'DbType.String', 7),
    ('01960000-0013-7007-8001-000000000009'::uuid, 'Parameter @device_id', 'device_id', 16, 'DbType.String', 8),
    ('01960000-0013-7007-8001-00000000000a'::uuid, 'Parameter @token', 'token', 16, 'DbType.String', 9),
    ('01960000-0013-7007-8001-00000000000b'::uuid, 'Parameter @refresh_token', 'refresh_token', 16, 'DbType.String', 10),
    ('01960000-0013-7007-8001-00000000000c'::uuid, 'Parameter @permission', 'permission', 11, 'DbType.Int32', 11),
    ('01960000-0013-7007-8001-00000000000d'::uuid, 'Parameter @session_id', 'session_id', 16, 'DbType.String', 12),
    ('01960000-0013-7007-8001-00000000000e'::uuid, 'Parameter @minute_expire', 'minute_expire', 11, 'DbType.Int32', 13),
    ('01960000-0013-7007-8001-00000000000f'::uuid, 'Parameter @token_status', 'token_status', 11, 'DbType.Int32', 14),
    ('01960000-0013-7007-8001-000000000010'::uuid, 'Parameter @avatar_url', 'avatar_url', 16, 'DbType.String', 15),
    ('01960000-0013-7007-8001-000000000011'::uuid, 'Parameter @email', 'email', 16, 'DbType.String', 16),
    ('01960000-0013-7007-8001-000000000012'::uuid, 'Parameter @refresh_token_date', 'refresh_token_date', 27, 'DbType.DateTimeOffset', 17),
    ('01960000-0013-7007-8001-000000000013'::uuid, 'Parameter @last_sync_date', 'last_sync_date', 27, 'DbType.DateTimeOffset', 18),
    ('01960000-0013-7007-8001-000000000014'::uuid, 'Parameter @created_at', 'created_at', 27, 'DbType.DateTimeOffset', 19),
    ('01960000-0013-7007-8001-000000000015'::uuid, 'Parameter @updated_at', 'updated_at', 27, 'DbType.DateTimeOffset', 20)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_hist_insert' AND t.db_type = 7;

-- 20. account_group_upsert (db_type=7, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0014-7007-8000-000000000000'::uuid,
    'account_group_upsert',
    'Upsert account group membership',
    NULL,
    $sql${"op":"index","index":"acc_srv_account_group","id":"@id","refresh":true,"document":{"id":"@id","acc_srv_account_leader_id":"@acc_srv_account_leader_id","acc_srv_account_member":"@acc_srv_account_member","group_name":"@group_name","group_type":"@group_type","created_at":"@created_at","updated_at":"@updated_at"}}$sql$,
    1,
    'AccountService.AccountGroupService',
    7,
    3
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_upsert' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0014-7007-8001-000000000001'::uuid, 'Parameter @id', 'id', 9, 'DbType.Guid', 0),
    ('01960000-0014-7007-8001-000000000002'::uuid, 'Parameter @acc_srv_account_leader_id', 'acc_srv_account_leader_id', 9, 'DbType.Guid', 1),
    ('01960000-0014-7007-8001-000000000003'::uuid, 'Parameter @acc_srv_account_member', 'acc_srv_account_member', 9, 'DbType.Guid', 2),
    ('01960000-0014-7007-8001-000000000004'::uuid, 'Parameter @group_name', 'group_name', 16, 'DbType.String', 3),
    ('01960000-0014-7007-8001-000000000005'::uuid, 'Parameter @group_type', 'group_type', 11, 'DbType.Int32', 4),
    ('01960000-0014-7007-8001-000000000006'::uuid, 'Parameter @created_at', 'created_at', 27, 'DbType.DateTimeOffset', 5),
    ('01960000-0014-7007-8001-000000000007'::uuid, 'Parameter @updated_at', 'updated_at', 27, 'DbType.DateTimeOffset', 6)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_upsert' AND t.db_type = 7;

-- 21. account_group_get_by_group_ids (db_type=7, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0015-7007-8000-000000000000'::uuid,
    'account_group_get_by_group_ids',
    'Get account groups by group_ids with paging',
    NULL,
    $sql${"op":"search","index":"acc_srv_account_group","query":{"terms":{"id.keyword":"@group_ids"}},"size":"@page_size","from":"@page_index"}$sql$,
    1,
    'AccountService.AccountGroupService',
    7,
    2
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_get_by_group_ids' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0015-7007-8001-000000000001'::uuid, 'Parameter @group_ids', 'group_ids', 13, 'DbType.Object', 0),
    ('01960000-0015-7007-8001-000000000002'::uuid, 'Parameter @page_size', 'page_size', 11, 'DbType.Int32', 1),
    ('01960000-0015-7007-8001-000000000003'::uuid, 'Parameter @page_index', 'page_index', 11, 'DbType.Int32', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_get_by_group_ids' AND t.db_type = 7;

-- 22. account_group_delete_member (db_type=7, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0016-7007-8000-000000000000'::uuid,
    'account_group_delete_member',
    'Delete account group member or group entry',
    NULL,
    $sql${"op":"deleteByQuery","index":"acc_srv_account_group","refresh":true,"query":{"bool":{"must":[{"term":{"id.keyword":"@id"}},{"term":{"acc_srv_account_leader_id.keyword":"@acc_srv_account_leader_id"}},{"term":{"acc_srv_account_member.keyword":"@acc_srv_account_member"}}]}}}$sql$,
    1,
    'AccountService.AccountGroupService',
    7,
    3
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_delete_member' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0016-7007-8001-000000000001'::uuid, 'Parameter @id', 'id', 9, 'DbType.Guid', 0),
    ('01960000-0016-7007-8001-000000000002'::uuid, 'Parameter @acc_srv_account_leader_id', 'acc_srv_account_leader_id', 9, 'DbType.Guid', 1),
    ('01960000-0016-7007-8001-000000000003'::uuid, 'Parameter @acc_srv_account_member', 'acc_srv_account_member', 9, 'DbType.Guid', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_delete_member' AND t.db_type = 7;

-- 23. account_permission_controller_upsert (db_type=7, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0017-7007-8000-000000000000'::uuid,
    'account_permission_controller_upsert',
    'Upsert permission controller metadata',
    NULL,
    $sql${"op":"index","index":"acc_srv_account_permission_controller","id":"@host_code:@code","refresh":true,"document":{"host_code":"@host_code","version_id":"@version_id","code":"@code","permission":"@permission","description":"@description","required_permission":"@required_permission","created_at":"@created_at","updated_at":"@updated_at"}}$sql$,
    1,
    'AccountService.AccountPermissionService',
    7,
    3
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_controller_upsert' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0017-7007-8001-000000000001'::uuid, 'Parameter @host_code', 'host_code', 16, 'DbType.String', 0),
    ('01960000-0017-7007-8001-000000000002'::uuid, 'Parameter @version_id', 'version_id', 9, 'DbType.Guid', 1),
    ('01960000-0017-7007-8001-000000000003'::uuid, 'Parameter @code', 'code', 16, 'DbType.String', 2),
    ('01960000-0017-7007-8001-000000000004'::uuid, 'Parameter @permission', 'permission', 11, 'DbType.Int32', 3),
    ('01960000-0017-7007-8001-000000000005'::uuid, 'Parameter @description', 'description', 16, 'DbType.String', 4),
    ('01960000-0017-7007-8001-000000000006'::uuid, 'Parameter @required_permission', 'required_permission', 11, 'DbType.Int32', 5),
    ('01960000-0017-7007-8001-000000000007'::uuid, 'Parameter @created_at', 'created_at', 27, 'DbType.DateTimeOffset', 6),
    ('01960000-0017-7007-8001-000000000008'::uuid, 'Parameter @updated_at', 'updated_at', 27, 'DbType.DateTimeOffset', 7)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_controller_upsert' AND t.db_type = 7;

-- 24. account_permission_controller_get_by_codes (db_type=7, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0018-7007-8000-000000000000'::uuid,
    'account_permission_controller_get_by_codes',
    'Get permission controllers by codes',
    NULL,
    $sql${"op":"search","index":"acc_srv_account_permission_controller","query":{"terms":{"code.keyword":"@codes"}}}$sql$,
    1,
    'AccountService.AccountPermissionService',
    7,
    2
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_controller_get_by_codes' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0018-7007-8001-000000000001'::uuid, 'Parameter @codes', 'codes', 13, 'DbType.Object', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_controller_get_by_codes' AND t.db_type = 7;

-- 25. account_exception_controller_delete_old_version_by_host_code (db_type=7, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0019-7007-8000-000000000000'::uuid,
    'account_exception_controller_delete_old_version_by_host_code',
    'Delete outdated permission controllers for host_code',
    NULL,
    $sql${"op":"deleteByQuery","index":"acc_srv_account_permission_controller","refresh":true,"query":{"bool":{"must":[{"term":{"host_code.keyword":"@host_code"}}],"must_not":[{"term":{"version_id.keyword":"@version_id"}}]}}}$sql$,
    1,
    'AccountService.AccountPermissionService',
    7,
    3
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_delete_old_version_by_host_code' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0019-7007-8001-000000000001'::uuid, 'Parameter @host_code', 'host_code', 16, 'DbType.String', 0),
    ('01960000-0019-7007-8001-000000000002'::uuid, 'Parameter @version_id', 'version_id', 9, 'DbType.Guid', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_delete_old_version_by_host_code' AND t.db_type = 7;

-- 26. account_permission_exception_upsert (db_type=7, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001a-7007-8000-000000000000'::uuid,
    'account_permission_exception_upsert',
    'Upsert account permission exception',
    NULL,
    $sql${"op":"index","index":"acc_srv_account_permission_exception","id":"@acc_srv_account_id:@acc_srv_account_permission_controller_code","refresh":true,"document":{"acc_srv_account_id":"@acc_srv_account_id","acc_srv_account_permission_controller_code":"@acc_srv_account_permission_controller_code","access_permission":"@access_permission","created_at":"@created_at","updated_at":"@updated_at"}}$sql$,
    1,
    'AccountService.AccountPermissionService',
    7,
    3
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_upsert' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001a-7007-8001-000000000001'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 9, 'DbType.Guid', 0),
    ('01960000-001a-7007-8001-000000000002'::uuid, 'Parameter @acc_srv_account_permission_controller_code', 'acc_srv_account_permission_controller_code', 16, 'DbType.String', 1),
    ('01960000-001a-7007-8001-000000000003'::uuid, 'Parameter @access_permission', 'access_permission', 11, 'DbType.Int32', 2),
    ('01960000-001a-7007-8001-000000000004'::uuid, 'Parameter @created_at', 'created_at', 27, 'DbType.DateTimeOffset', 3),
    ('01960000-001a-7007-8001-000000000005'::uuid, 'Parameter @updated_at', 'updated_at', 27, 'DbType.DateTimeOffset', 4)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_exception_upsert' AND t.db_type = 7;

-- 27. account_exception_controller_get_by_account_id (db_type=7, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001b-7007-8000-000000000000'::uuid,
    'account_exception_controller_get_by_account_id',
    'Get permission exceptions by account_id',
    NULL,
    $sql${"op":"search","index":"acc_srv_account_permission_exception","query":{"term":{"acc_srv_account_id.keyword":"@account_id"}}}$sql$,
    1,
    'AccountService.AccountPermissionService',
    7,
    2
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_get_by_account_id' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001b-7007-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 9, 'DbType.Guid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_get_by_account_id' AND t.db_type = 7;

-- 28. account_exception_controller_get_by_account_id_and_controller_codes (db_type=7, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001c-7007-8000-000000000000'::uuid,
    'account_exception_controller_get_by_account_id_and_controller_codes',
    'Get permission exceptions by account_id and controller_codes',
    NULL,
    $sql${"op":"search","index":"acc_srv_account_permission_exception","query":{"bool":{"must":[{"term":{"acc_srv_account_id.keyword":"@account_id"}},{"terms":{"acc_srv_account_permission_controller_code.keyword":"@controller_codes"}}]}}}$sql$,
    1,
    'AccountService.AccountPermissionService',
    7,
    2
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_get_by_account_id_and_controller_codes' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001c-7007-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 9, 'DbType.Guid', 0),
    ('01960000-001c-7007-8001-000000000002'::uuid, 'Parameter @controller_codes', 'controller_codes', 13, 'DbType.Object', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_get_by_account_id_and_controller_codes' AND t.db_type = 7;

-- 29. account_group_permission_get_list_code_by_group_ids (db_type=7, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001d-7007-8000-000000000000'::uuid,
    'account_group_permission_get_list_code_by_group_ids',
    'Get distinct permission controller codes by group_ids',
    NULL,
    $sql${"op":"search","index":"acc_srv_account_group_permission_controller","query":{"terms":{"acc_srv_account_group_id.keyword":"@group_ids"}},"sort":[{"created_at":{"order":"desc"}}]}$sql$,
    1,
    'HCare.AccountService.PermissionControllerService',
    7,
    2
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_permission_get_list_code_by_group_ids' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001d-7007-8001-000000000001'::uuid, 'Parameter @group_ids', 'group_ids', 13, 'DbType.Object', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_permission_get_list_code_by_group_ids' AND t.db_type = 7;

-- 30. account_login_info_to_hist (db_type=7, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001e-7007-8000-000000000000'::uuid,
    'account_login_info_to_hist',
    'Archive expired or logged-out login rows into login_hist',
    NULL,
    $sql${"op":"deleteByQuery","index":"acc_srv_account_login","refresh":true,"query":{"term":{"token_status":0}}}$sql$,
    1,
    'AccountService.AuthenService',
    7,
    3
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_to_hist' AND db_type = 7);

-- 31. account_permission_exception_delete_orphaned (db_type=7, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001f-7007-8000-000000000000'::uuid,
    'account_permission_exception_delete_orphaned',
    'Delete orphaned permission exception rows',
    NULL,
    $sql${"op":"deleteByQuery","index":"acc_srv_account_permission_exception","refresh":true,"query":{"bool":{"must_not":[{"exists":{"field":"acc_srv_account_permission_controller_code"}}]}}}$sql$,
    1,
    'AccountService.AccountPermissionService',
    7,
    3
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_delete_orphaned' AND db_type = 7);

-- 32. account_permission_exception_reconcile (db_type=7, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0020-7007-8000-000000000000'::uuid,
    'account_permission_exception_reconcile',
    'Reconcile redundant permission exceptions matching controller bitmask',
    NULL,
    $sql${"op":"deleteByQuery","index":"acc_srv_account_permission_exception","refresh":true,"query":{"bool":{"must":[{"terms":{"acc_srv_account_permission_controller_code.keyword":"@controller_codes"}}],"should":[{"term":{"access_permission":"@enable_access"}},{"term":{"access_permission":"@disable_access"}}],"minimum_should_match":1}}}$sql$,
    1,
    'AccountService.AccountPermissionService',
    7,
    3
)
ON CONFLICT (code, db_type) DO UPDATE SET
    description = EXCLUDED.description,
    execfunc = EXCLUDED.execfunc,
    query = EXCLUDED.query,
    exectype = EXCLUDED.exectype,
    service_name = EXCLUDED.service_name,
    access_mode = EXCLUDED.access_mode;

DELETE FROM public.fld_query_master
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_reconcile' AND db_type = 7);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0020-7007-8001-000000000001'::uuid, 'Parameter @controller_codes', 'controller_codes', 13, 'DbType.Object', 0),
    ('01960000-0020-7007-8001-000000000002'::uuid, 'Parameter @enable_access', 'enable_access', 11, 'DbType.Int32', 1),
    ('01960000-0020-7007-8001-000000000003'::uuid, 'Parameter @disable_access', 'disable_access', 11, 'DbType.Int32', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_exception_reconcile' AND t.db_type = 7;

COMMIT;

