-- Seed all 32 Account operations for EDb.Sqlite (14) and EDb.DuckDb (15)
BEGIN;

-- 1. account_insert (db_type=14, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0001-700e-8000-000000000000'::uuid,
    'account_insert',
    'Insert new account record',
    NULL,
    $sql$INSERT INTO acc_srv_account (id, username, password, full_name, phone_number, avatar_url, permission, email, status, created_at, updated_at)
VALUES (@id, @username, @password, @full_name, @phone_number, @avatar_url, @permission, @email, @status, COALESCE(@created_at, CURRENT_TIMESTAMP), COALESCE(@updated_at, CURRENT_TIMESTAMP))
ON CONFLICT (id) DO UPDATE SET username=excluded.username, password=excluded.password, full_name=excluded.full_name, phone_number=excluded.phone_number, avatar_url=excluded.avatar_url, permission=excluded.permission, email=excluded.email, status=excluded.status, updated_at=excluded.updated_at;$sql$,
    1,
    'AccountService.AuthenticationService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_insert' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0001-700e-8001-000000000001'::uuid, 'Parameter @id', 'id', 16, 'DbType.String', 0),
    ('01960000-0001-700e-8001-000000000002'::uuid, 'Parameter @username', 'username', 16, 'DbType.String', 1),
    ('01960000-0001-700e-8001-000000000003'::uuid, 'Parameter @password', 'password', 16, 'DbType.String', 2),
    ('01960000-0001-700e-8001-000000000004'::uuid, 'Parameter @full_name', 'full_name', 16, 'DbType.String', 3),
    ('01960000-0001-700e-8001-000000000005'::uuid, 'Parameter @phone_number', 'phone_number', 16, 'DbType.String', 4),
    ('01960000-0001-700e-8001-000000000006'::uuid, 'Parameter @avatar_url', 'avatar_url', 16, 'DbType.String', 5),
    ('01960000-0001-700e-8001-000000000007'::uuid, 'Parameter @permission', 'permission', 11, 'DbType.Int32', 6),
    ('01960000-0001-700e-8001-000000000008'::uuid, 'Parameter @email', 'email', 16, 'DbType.String', 7),
    ('01960000-0001-700e-8001-000000000009'::uuid, 'Parameter @status', 'status', 11, 'DbType.Int32', 8),
    ('01960000-0001-700e-8001-00000000000a'::uuid, 'Parameter @created_at', 'created_at', 26, 'DbType.DateTime2', 9),
    ('01960000-0001-700e-8001-00000000000b'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'DbType.DateTime2', 10)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_insert' AND t.db_type = 14;

-- 2. account_get_by_id (db_type=14, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0002-700e-8000-000000000000'::uuid,
    'account_get_by_id',
    'Get account by primary id',
    NULL,
    $sql$SELECT * FROM acc_srv_account WHERE id = @id;$sql$,
    1,
    'AccountService.AuthenService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_id' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0002-700e-8001-000000000001'::uuid, 'Parameter @id', 'id', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_id' AND t.db_type = 14;

-- 3. account_get_by_ids (db_type=14, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0003-700e-8000-000000000000'::uuid,
    'account_get_by_ids',
    'Get accounts by list of ids',
    NULL,
    $sql$SELECT * FROM acc_srv_account WHERE (',' || @ids || ',') LIKE ('%,' || id || ',%');$sql$,
    1,
    'AccountService.AuthenService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_ids' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0003-700e-8001-000000000001'::uuid, 'Parameter @ids', 'ids', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_ids' AND t.db_type = 14;

-- 4. account_get_by_username_or_phone_number_or_email (db_type=14, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0004-700e-8000-000000000000'::uuid,
    'account_get_by_username_or_phone_number_or_email',
    'Get accounts matching username, phone_number, or email',
    NULL,
    $sql$SELECT * FROM acc_srv_account WHERE LOWER(username) = LOWER(@username) OR LOWER(phone_number) = LOWER(@phone_number) OR LOWER(email) = LOWER(@email);$sql$,
    1,
    'AccountService.AuthenService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_username_or_phone_number_or_email' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0004-700e-8001-000000000001'::uuid, 'Parameter @username', 'username', 16, 'DbType.String', 0),
    ('01960000-0004-700e-8001-000000000002'::uuid, 'Parameter @phone_number', 'phone_number', 16, 'DbType.String', 1),
    ('01960000-0004-700e-8001-000000000003'::uuid, 'Parameter @email', 'email', 16, 'DbType.String', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_username_or_phone_number_or_email' AND t.db_type = 14;

-- 5. account_get_by_username_and_password (db_type=14, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0005-700e-8000-000000000000'::uuid,
    'account_get_by_username_and_password',
    'Authenticate account by username/phone and password',
    NULL,
    $sql$SELECT * FROM acc_srv_account WHERE (LOWER(username) = LOWER(@username) OR phone_number = @username) AND password = @password;$sql$,
    1,
    'AccountService.AuthenService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_username_and_password' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0005-700e-8001-000000000001'::uuid, 'Parameter @username', 'username', 16, 'DbType.String', 0),
    ('01960000-0005-700e-8001-000000000002'::uuid, 'Parameter @password', 'password', 16, 'DbType.String', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_username_and_password' AND t.db_type = 14;

-- 6. account_update_status (db_type=14, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0006-700e-8000-000000000000'::uuid,
    'account_update_status',
    'Update account status',
    NULL,
    $sql$UPDATE acc_srv_account SET status = @status, updated_at = COALESCE(@updated_at, CURRENT_TIMESTAMP) WHERE id = @id;$sql$,
    1,
    'AccountService.AccountService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_update_status' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0006-700e-8001-000000000001'::uuid, 'Parameter @id', 'id', 16, 'DbType.String', 0),
    ('01960000-0006-700e-8001-000000000002'::uuid, 'Parameter @status', 'status', 11, 'DbType.Int32', 1),
    ('01960000-0006-700e-8001-000000000003'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'DbType.DateTime2', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_update_status' AND t.db_type = 14;

-- 7. account_update_password (db_type=14, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0007-700e-8000-000000000000'::uuid,
    'account_update_password',
    'Update account password',
    NULL,
    $sql$UPDATE acc_srv_account SET password = @password, updated_at = COALESCE(@updated_at, CURRENT_TIMESTAMP) WHERE id = @id;$sql$,
    1,
    'AccountService.AccountService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_update_password' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0007-700e-8001-000000000001'::uuid, 'Parameter @id', 'id', 16, 'DbType.String', 0),
    ('01960000-0007-700e-8001-000000000002'::uuid, 'Parameter @password', 'password', 16, 'DbType.String', 1),
    ('01960000-0007-700e-8001-000000000003'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'DbType.DateTime2', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_update_password' AND t.db_type = 14;

-- 8. account_search (db_type=14, access_mode=1)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0008-700e-8000-000000000000'::uuid,
    'account_search',
    'Search active accounts with keyword, permissions, and paging',
    NULL,
    $sql$WITH filtered AS (
    SELECT a.*
    FROM acc_srv_account a
    WHERE (@keyword IS NULL OR LOWER(a.username) LIKE '%' || LOWER(@keyword) || '%' OR LOWER(a.full_name) LIKE '%' || LOWER(@keyword) || '%')
      AND (@permissions IS NULL OR @permissions = '' OR (',' || @permissions || ',') LIKE ('%,' || CAST(a.permission AS TEXT) || ',%'))
      AND a.status <> 0
)
SELECT f.*, (SELECT COUNT(*) FROM filtered) AS total_row
FROM filtered f
ORDER BY f.created_at
LIMIT @page_size OFFSET (@page_index * @page_size);$sql$,
    1,
    'AccountService.AccountService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_search' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0008-700e-8001-000000000001'::uuid, 'Parameter @keyword', 'keyword', 16, 'DbType.String', 0),
    ('01960000-0008-700e-8001-000000000002'::uuid, 'Parameter @permissions', 'permissions', 16, 'DbType.String', 1),
    ('01960000-0008-700e-8001-000000000003'::uuid, 'Parameter @page_size', 'page_size', 11, 'DbType.Int32', 2),
    ('01960000-0008-700e-8001-000000000004'::uuid, 'Parameter @page_index', 'page_index', 11, 'DbType.Int32', 3)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_search' AND t.db_type = 14;

-- 9. account_info_upsert (db_type=14, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0009-700e-8000-000000000000'::uuid,
    'account_info_upsert',
    'Upsert account profile info',
    NULL,
    $sql$INSERT INTO acc_srv_account_info (id, acc_srv_account_id, full_name, date_of_birth, gender, occupation, marital_status, bio, website, social_links, identification_number, passport_number, tax_code, company_name, company_address, status, current_lang_code, created_at, updated_at)
VALUES (@id, @acc_srv_account_id, @full_name, @date_of_birth, @gender, @occupation, @marital_status, @bio, @website, @social_links, @identification_number, @passport_number, @tax_code, @company_name, @company_address, @status, @current_lang_code, COALESCE(@created_at, CURRENT_TIMESTAMP), COALESCE(@updated_at, CURRENT_TIMESTAMP))
ON CONFLICT (id) DO UPDATE SET full_name=excluded.full_name, date_of_birth=excluded.date_of_birth, gender=excluded.gender, occupation=excluded.occupation, marital_status=excluded.marital_status, bio=excluded.bio, website=excluded.website, social_links=excluded.social_links, identification_number=excluded.identification_number, passport_number=excluded.passport_number, tax_code=excluded.tax_code, company_name=excluded.company_name, company_address=excluded.company_address, status=excluded.status, current_lang_code=excluded.current_lang_code, updated_at=excluded.updated_at;$sql$,
    1,
    'AccountService.AccountInfoService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_upsert' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0009-700e-8001-000000000001'::uuid, 'Parameter @id', 'id', 16, 'DbType.String', 0),
    ('01960000-0009-700e-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 16, 'DbType.String', 1),
    ('01960000-0009-700e-8001-000000000003'::uuid, 'Parameter @full_name', 'full_name', 16, 'DbType.String', 2),
    ('01960000-0009-700e-8001-000000000004'::uuid, 'Parameter @date_of_birth', 'date_of_birth', 5, 'DbType.Date', 3),
    ('01960000-0009-700e-8001-000000000005'::uuid, 'Parameter @gender', 'gender', 11, 'DbType.Int32', 4),
    ('01960000-0009-700e-8001-000000000006'::uuid, 'Parameter @occupation', 'occupation', 16, 'DbType.String', 5),
    ('01960000-0009-700e-8001-000000000007'::uuid, 'Parameter @marital_status', 'marital_status', 16, 'DbType.String', 6),
    ('01960000-0009-700e-8001-000000000008'::uuid, 'Parameter @bio', 'bio', 16, 'DbType.String', 7),
    ('01960000-0009-700e-8001-000000000009'::uuid, 'Parameter @website', 'website', 16, 'DbType.String', 8),
    ('01960000-0009-700e-8001-00000000000a'::uuid, 'Parameter @social_links', 'social_links', 16, 'DbType.String', 9),
    ('01960000-0009-700e-8001-00000000000b'::uuid, 'Parameter @identification_number', 'identification_number', 16, 'DbType.String', 10),
    ('01960000-0009-700e-8001-00000000000c'::uuid, 'Parameter @passport_number', 'passport_number', 16, 'DbType.String', 11),
    ('01960000-0009-700e-8001-00000000000d'::uuid, 'Parameter @tax_code', 'tax_code', 16, 'DbType.String', 12),
    ('01960000-0009-700e-8001-00000000000e'::uuid, 'Parameter @company_name', 'company_name', 16, 'DbType.String', 13),
    ('01960000-0009-700e-8001-00000000000f'::uuid, 'Parameter @company_address', 'company_address', 16, 'DbType.String', 14),
    ('01960000-0009-700e-8001-000000000010'::uuid, 'Parameter @status', 'status', 11, 'DbType.Int32', 15),
    ('01960000-0009-700e-8001-000000000011'::uuid, 'Parameter @current_lang_code', 'current_lang_code', 16, 'DbType.String', 16),
    ('01960000-0009-700e-8001-000000000012'::uuid, 'Parameter @created_at', 'created_at', 26, 'DbType.DateTime2', 17),
    ('01960000-0009-700e-8001-000000000013'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'DbType.DateTime2', 18)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_upsert' AND t.db_type = 14;

-- 10. account_info_active_get_by_id (db_type=14, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000a-700e-8000-000000000000'::uuid,
    'account_info_active_get_by_id',
    'Get active account info by account id',
    NULL,
    $sql$SELECT * FROM acc_srv_account_info WHERE acc_srv_account_id = @account_id AND status = 1;$sql$,
    1,
    'AccountService.AuthenService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_active_get_by_id' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000a-700e-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_active_get_by_id' AND t.db_type = 14;

-- 11. account_info_active_get_by_ids (db_type=14, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000b-700e-8000-000000000000'::uuid,
    'account_info_active_get_by_ids',
    'Get active account info by account ids',
    NULL,
    $sql$SELECT * FROM acc_srv_account_info WHERE (',' || @account_ids || ',') LIKE ('%,' || acc_srv_account_id || ',%') AND status = 1;$sql$,
    1,
    'HCare.AccountService.AuthenticationService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_active_get_by_ids' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000b-700e-8001-000000000001'::uuid, 'Parameter @account_ids', 'account_ids', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_active_get_by_ids' AND t.db_type = 14;

-- 12. account_address_upsert (db_type=14, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000c-700e-8000-000000000000'::uuid,
    'account_address_upsert',
    'Upsert account address',
    NULL,
    $sql$INSERT INTO acc_srv_account_address (id, acc_srv_account_id, country_id, province_id, district_id, ward_id, address_line, address_type, province_code, created_at, updated_at)
VALUES (@id, @acc_srv_account_id, @country_id, @province_id, @district_id, @ward_id, @address_line, @address_type, @province_code, COALESCE(@created_at, CURRENT_TIMESTAMP), COALESCE(@updated_at, CURRENT_TIMESTAMP))
ON CONFLICT (id) DO UPDATE SET country_id=excluded.country_id, province_id=excluded.province_id, district_id=excluded.district_id, ward_id=excluded.ward_id, address_line=excluded.address_line, address_type=excluded.address_type, province_code=excluded.province_code, updated_at=excluded.updated_at;$sql$,
    1,
    'AccountService.AccountInfoService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_address_upsert' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000c-700e-8001-000000000001'::uuid, 'Parameter @id', 'id', 16, 'DbType.String', 0),
    ('01960000-000c-700e-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 16, 'DbType.String', 1),
    ('01960000-000c-700e-8001-000000000003'::uuid, 'Parameter @country_id', 'country_id', 16, 'DbType.String', 2),
    ('01960000-000c-700e-8001-000000000004'::uuid, 'Parameter @province_id', 'province_id', 16, 'DbType.String', 3),
    ('01960000-000c-700e-8001-000000000005'::uuid, 'Parameter @district_id', 'district_id', 16, 'DbType.String', 4),
    ('01960000-000c-700e-8001-000000000006'::uuid, 'Parameter @ward_id', 'ward_id', 16, 'DbType.String', 5),
    ('01960000-000c-700e-8001-000000000007'::uuid, 'Parameter @address_line', 'address_line', 16, 'DbType.String', 6),
    ('01960000-000c-700e-8001-000000000008'::uuid, 'Parameter @address_type', 'address_type', 11, 'DbType.Int32', 7),
    ('01960000-000c-700e-8001-000000000009'::uuid, 'Parameter @province_code', 'province_code', 16, 'DbType.String', 8),
    ('01960000-000c-700e-8001-00000000000a'::uuid, 'Parameter @created_at', 'created_at', 26, 'DbType.DateTime2', 9),
    ('01960000-000c-700e-8001-00000000000b'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'DbType.DateTime2', 10)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_address_upsert' AND t.db_type = 14;

-- 13. account_addresses_get_by_ids (db_type=14, access_mode=1)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000d-700e-8000-000000000000'::uuid,
    'account_addresses_get_by_ids',
    'Get account addresses by address ids',
    NULL,
    $sql$SELECT * FROM acc_srv_account_address WHERE (',' || @ids || ',') LIKE ('%,' || id || ',%');$sql$,
    1,
    'HCare.AccountService.AccountInfoService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_addresses_get_by_ids' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000d-700e-8001-000000000001'::uuid, 'Parameter @ids', 'ids', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_addresses_get_by_ids' AND t.db_type = 14;

-- 14. account_addresses_default_get_by_account_ids (db_type=14, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000e-700e-8000-000000000000'::uuid,
    'account_addresses_default_get_by_account_ids',
    'Get default addresses by account ids',
    NULL,
    $sql$SELECT * FROM acc_srv_account_address WHERE (',' || @account_ids || ',') LIKE ('%,' || acc_srv_account_id || ',%') AND address_type = 1;$sql$,
    1,
    'HCare.AccountService.AuthenticationService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_addresses_default_get_by_account_ids' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000e-700e-8001-000000000001'::uuid, 'Parameter @account_ids', 'account_ids', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_addresses_default_get_by_account_ids' AND t.db_type = 14;

-- 15. account_login_upsert (db_type=14, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000f-700e-8000-000000000000'::uuid,
    'account_login_upsert',
    'Upsert active login session',
    NULL,
    $sql$INSERT INTO acc_srv_account_login (id, acc_srv_account_id, username, password, auth_type, login_type, full_name, phone_number, device_id, token, refresh_token, permission, session_id, minute_expire, token_status, avatar_url, email, refresh_token_date, last_sync_date, created_at, updated_at)
VALUES (@id, @acc_srv_account_id, @username, @password, @auth_type, @login_type, @full_name, @phone_number, @device_id, @token, @refresh_token, @permission, @session_id, @minute_expire, @token_status, @avatar_url, @email, @refresh_token_date, COALESCE(@last_sync_date, CURRENT_TIMESTAMP), COALESCE(@created_at, CURRENT_TIMESTAMP), COALESCE(@updated_at, CURRENT_TIMESTAMP))
ON CONFLICT (id) DO UPDATE SET token=excluded.token, refresh_token=excluded.refresh_token, permission=excluded.permission, minute_expire=excluded.minute_expire, token_status=excluded.token_status, refresh_token_date=excluded.refresh_token_date, last_sync_date=excluded.last_sync_date, updated_at=excluded.updated_at;$sql$,
    1,
    'AccountService.AuthenService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_upsert' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000f-700e-8001-000000000001'::uuid, 'Parameter @id', 'id', 16, 'DbType.String', 0),
    ('01960000-000f-700e-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 16, 'DbType.String', 1),
    ('01960000-000f-700e-8001-000000000003'::uuid, 'Parameter @username', 'username', 16, 'DbType.String', 2),
    ('01960000-000f-700e-8001-000000000004'::uuid, 'Parameter @password', 'password', 16, 'DbType.String', 3),
    ('01960000-000f-700e-8001-000000000005'::uuid, 'Parameter @auth_type', 'auth_type', 11, 'DbType.Int32', 4),
    ('01960000-000f-700e-8001-000000000006'::uuid, 'Parameter @login_type', 'login_type', 11, 'DbType.Int32', 5),
    ('01960000-000f-700e-8001-000000000007'::uuid, 'Parameter @full_name', 'full_name', 16, 'DbType.String', 6),
    ('01960000-000f-700e-8001-000000000008'::uuid, 'Parameter @phone_number', 'phone_number', 16, 'DbType.String', 7),
    ('01960000-000f-700e-8001-000000000009'::uuid, 'Parameter @device_id', 'device_id', 16, 'DbType.String', 8),
    ('01960000-000f-700e-8001-00000000000a'::uuid, 'Parameter @token', 'token', 16, 'DbType.String', 9),
    ('01960000-000f-700e-8001-00000000000b'::uuid, 'Parameter @refresh_token', 'refresh_token', 16, 'DbType.String', 10),
    ('01960000-000f-700e-8001-00000000000c'::uuid, 'Parameter @permission', 'permission', 11, 'DbType.Int32', 11),
    ('01960000-000f-700e-8001-00000000000d'::uuid, 'Parameter @session_id', 'session_id', 16, 'DbType.String', 12),
    ('01960000-000f-700e-8001-00000000000e'::uuid, 'Parameter @minute_expire', 'minute_expire', 11, 'DbType.Int32', 13),
    ('01960000-000f-700e-8001-00000000000f'::uuid, 'Parameter @token_status', 'token_status', 11, 'DbType.Int32', 14),
    ('01960000-000f-700e-8001-000000000010'::uuid, 'Parameter @avatar_url', 'avatar_url', 16, 'DbType.String', 15),
    ('01960000-000f-700e-8001-000000000011'::uuid, 'Parameter @email', 'email', 16, 'DbType.String', 16),
    ('01960000-000f-700e-8001-000000000012'::uuid, 'Parameter @refresh_token_date', 'refresh_token_date', 26, 'DbType.DateTime2', 17),
    ('01960000-000f-700e-8001-000000000013'::uuid, 'Parameter @last_sync_date', 'last_sync_date', 26, 'DbType.DateTime2', 18),
    ('01960000-000f-700e-8001-000000000014'::uuid, 'Parameter @created_at', 'created_at', 26, 'DbType.DateTime2', 19),
    ('01960000-000f-700e-8001-000000000015'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'DbType.DateTime2', 20)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_upsert' AND t.db_type = 14;

-- 16. account_login_info_get_by_session_id (db_type=14, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0010-700e-8000-000000000000'::uuid,
    'account_login_info_get_by_session_id',
    'Get login session by session_id',
    NULL,
    $sql$SELECT * FROM acc_srv_account_login WHERE session_id = @session_id;$sql$,
    1,
    'AccountService.AuthenService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_get_by_session_id' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0010-700e-8001-000000000001'::uuid, 'Parameter @session_id', 'session_id', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_info_get_by_session_id' AND t.db_type = 14;

-- 17. account_login_info_get_by_refresh_token (db_type=14, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0011-700e-8000-000000000000'::uuid,
    'account_login_info_get_by_refresh_token',
    'Get login session by refresh_token',
    NULL,
    $sql$SELECT * FROM acc_srv_account_login WHERE refresh_token = @refresh_token;$sql$,
    1,
    'AccountService.AuthenService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_get_by_refresh_token' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0011-700e-8001-000000000001'::uuid, 'Parameter @refresh_token', 'refresh_token', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_info_get_by_refresh_token' AND t.db_type = 14;

-- 18. account_login_logout_by_session_id (db_type=14, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0012-700e-8000-000000000000'::uuid,
    'account_login_logout_by_session_id',
    'Invalidate login session by session_id',
    NULL,
    $sql$UPDATE acc_srv_account_login SET token_status = 0, updated_at = COALESCE(@updated_at, CURRENT_TIMESTAMP) WHERE session_id = @session_id;$sql$,
    1,
    'AccountService.AuthenService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_logout_by_session_id' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0012-700e-8001-000000000001'::uuid, 'Parameter @session_id', 'session_id', 16, 'DbType.String', 0),
    ('01960000-0012-700e-8001-000000000002'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'DbType.DateTime2', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_logout_by_session_id' AND t.db_type = 14;

-- 19. account_login_hist_insert (db_type=14, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0013-700e-8000-000000000000'::uuid,
    'account_login_hist_insert',
    'Insert login history record',
    NULL,
    $sql$INSERT OR IGNORE INTO acc_srv_account_login_hist (id, acc_srv_account_id, username, password, auth_type, login_type, full_name, phone_number, device_id, token, refresh_token, permission, session_id, minute_expire, token_status, avatar_url, email, refresh_token_date, last_sync_date, created_at, updated_at)
VALUES (@id, @acc_srv_account_id, @username, @password, @auth_type, @login_type, @full_name, @phone_number, @device_id, @token, @refresh_token, @permission, @session_id, @minute_expire, @token_status, @avatar_url, @email, @refresh_token_date, COALESCE(@last_sync_date, CURRENT_TIMESTAMP), COALESCE(@created_at, CURRENT_TIMESTAMP), COALESCE(@updated_at, CURRENT_TIMESTAMP));$sql$,
    1,
    'AccountService.AuthenService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_hist_insert' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0013-700e-8001-000000000001'::uuid, 'Parameter @id', 'id', 16, 'DbType.String', 0),
    ('01960000-0013-700e-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 16, 'DbType.String', 1),
    ('01960000-0013-700e-8001-000000000003'::uuid, 'Parameter @username', 'username', 16, 'DbType.String', 2),
    ('01960000-0013-700e-8001-000000000004'::uuid, 'Parameter @password', 'password', 16, 'DbType.String', 3),
    ('01960000-0013-700e-8001-000000000005'::uuid, 'Parameter @auth_type', 'auth_type', 11, 'DbType.Int32', 4),
    ('01960000-0013-700e-8001-000000000006'::uuid, 'Parameter @login_type', 'login_type', 11, 'DbType.Int32', 5),
    ('01960000-0013-700e-8001-000000000007'::uuid, 'Parameter @full_name', 'full_name', 16, 'DbType.String', 6),
    ('01960000-0013-700e-8001-000000000008'::uuid, 'Parameter @phone_number', 'phone_number', 16, 'DbType.String', 7),
    ('01960000-0013-700e-8001-000000000009'::uuid, 'Parameter @device_id', 'device_id', 16, 'DbType.String', 8),
    ('01960000-0013-700e-8001-00000000000a'::uuid, 'Parameter @token', 'token', 16, 'DbType.String', 9),
    ('01960000-0013-700e-8001-00000000000b'::uuid, 'Parameter @refresh_token', 'refresh_token', 16, 'DbType.String', 10),
    ('01960000-0013-700e-8001-00000000000c'::uuid, 'Parameter @permission', 'permission', 11, 'DbType.Int32', 11),
    ('01960000-0013-700e-8001-00000000000d'::uuid, 'Parameter @session_id', 'session_id', 16, 'DbType.String', 12),
    ('01960000-0013-700e-8001-00000000000e'::uuid, 'Parameter @minute_expire', 'minute_expire', 11, 'DbType.Int32', 13),
    ('01960000-0013-700e-8001-00000000000f'::uuid, 'Parameter @token_status', 'token_status', 11, 'DbType.Int32', 14),
    ('01960000-0013-700e-8001-000000000010'::uuid, 'Parameter @avatar_url', 'avatar_url', 16, 'DbType.String', 15),
    ('01960000-0013-700e-8001-000000000011'::uuid, 'Parameter @email', 'email', 16, 'DbType.String', 16),
    ('01960000-0013-700e-8001-000000000012'::uuid, 'Parameter @refresh_token_date', 'refresh_token_date', 26, 'DbType.DateTime2', 17),
    ('01960000-0013-700e-8001-000000000013'::uuid, 'Parameter @last_sync_date', 'last_sync_date', 26, 'DbType.DateTime2', 18),
    ('01960000-0013-700e-8001-000000000014'::uuid, 'Parameter @created_at', 'created_at', 26, 'DbType.DateTime2', 19),
    ('01960000-0013-700e-8001-000000000015'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'DbType.DateTime2', 20)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_hist_insert' AND t.db_type = 14;

-- 20. account_group_upsert (db_type=14, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0014-700e-8000-000000000000'::uuid,
    'account_group_upsert',
    'Upsert account group membership',
    NULL,
    $sql$INSERT INTO acc_srv_account_group (id, acc_srv_account_leader_id, acc_srv_account_member, group_name, group_type, created_at, updated_at)
VALUES (@id, @acc_srv_account_leader_id, @acc_srv_account_member, @group_name, @group_type, COALESCE(@created_at, CURRENT_TIMESTAMP), COALESCE(@updated_at, CURRENT_TIMESTAMP))
ON CONFLICT (id, acc_srv_account_leader_id, acc_srv_account_member) DO UPDATE SET group_name=excluded.group_name, group_type=excluded.group_type, updated_at=excluded.updated_at;$sql$,
    1,
    'AccountService.AccountGroupService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_upsert' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0014-700e-8001-000000000001'::uuid, 'Parameter @id', 'id', 16, 'DbType.String', 0),
    ('01960000-0014-700e-8001-000000000002'::uuid, 'Parameter @acc_srv_account_leader_id', 'acc_srv_account_leader_id', 16, 'DbType.String', 1),
    ('01960000-0014-700e-8001-000000000003'::uuid, 'Parameter @acc_srv_account_member', 'acc_srv_account_member', 16, 'DbType.String', 2),
    ('01960000-0014-700e-8001-000000000004'::uuid, 'Parameter @group_name', 'group_name', 16, 'DbType.String', 3),
    ('01960000-0014-700e-8001-000000000005'::uuid, 'Parameter @group_type', 'group_type', 11, 'DbType.Int32', 4),
    ('01960000-0014-700e-8001-000000000006'::uuid, 'Parameter @created_at', 'created_at', 26, 'DbType.DateTime2', 5),
    ('01960000-0014-700e-8001-000000000007'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'DbType.DateTime2', 6)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_upsert' AND t.db_type = 14;

-- 21. account_group_get_by_group_ids (db_type=14, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0015-700e-8000-000000000000'::uuid,
    'account_group_get_by_group_ids',
    'Get account groups by group_ids with paging',
    NULL,
    $sql$SELECT * FROM acc_srv_account_group WHERE (',' || @group_ids || ',') LIKE ('%,' || id || ',%') ORDER BY id, created_at LIMIT @page_size OFFSET (@page_index * @page_size);$sql$,
    1,
    'AccountService.AccountGroupService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_get_by_group_ids' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0015-700e-8001-000000000001'::uuid, 'Parameter @group_ids', 'group_ids', 16, 'DbType.String', 0),
    ('01960000-0015-700e-8001-000000000002'::uuid, 'Parameter @page_size', 'page_size', 11, 'DbType.Int32', 1),
    ('01960000-0015-700e-8001-000000000003'::uuid, 'Parameter @page_index', 'page_index', 11, 'DbType.Int32', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_get_by_group_ids' AND t.db_type = 14;

-- 22. account_group_delete_member (db_type=14, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0016-700e-8000-000000000000'::uuid,
    'account_group_delete_member',
    'Delete account group member or group entry',
    NULL,
    $sql$DELETE FROM acc_srv_account_group WHERE id = @id AND acc_srv_account_leader_id = @acc_srv_account_leader_id AND acc_srv_account_member = @acc_srv_account_member;$sql$,
    1,
    'AccountService.AccountGroupService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_delete_member' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0016-700e-8001-000000000001'::uuid, 'Parameter @id', 'id', 16, 'DbType.String', 0),
    ('01960000-0016-700e-8001-000000000002'::uuid, 'Parameter @acc_srv_account_leader_id', 'acc_srv_account_leader_id', 16, 'DbType.String', 1),
    ('01960000-0016-700e-8001-000000000003'::uuid, 'Parameter @acc_srv_account_member', 'acc_srv_account_member', 16, 'DbType.String', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_delete_member' AND t.db_type = 14;

-- 23. account_permission_controller_upsert (db_type=14, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0017-700e-8000-000000000000'::uuid,
    'account_permission_controller_upsert',
    'Upsert permission controller metadata',
    NULL,
    $sql$INSERT INTO acc_srv_account_permission_controller (host_code, version_id, code, permission, description, required_permission, created_at, updated_at)
VALUES (@host_code, @version_id, @code, @permission, @description, @required_permission, COALESCE(@created_at, CURRENT_TIMESTAMP), COALESCE(@updated_at, CURRENT_TIMESTAMP))
ON CONFLICT (host_code, code) DO UPDATE SET version_id=excluded.version_id, permission=excluded.permission, description=excluded.description, required_permission=excluded.required_permission, updated_at=excluded.updated_at;$sql$,
    1,
    'AccountService.AccountPermissionService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_controller_upsert' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0017-700e-8001-000000000001'::uuid, 'Parameter @host_code', 'host_code', 16, 'DbType.String', 0),
    ('01960000-0017-700e-8001-000000000002'::uuid, 'Parameter @version_id', 'version_id', 16, 'DbType.String', 1),
    ('01960000-0017-700e-8001-000000000003'::uuid, 'Parameter @code', 'code', 16, 'DbType.String', 2),
    ('01960000-0017-700e-8001-000000000004'::uuid, 'Parameter @permission', 'permission', 11, 'DbType.Int32', 3),
    ('01960000-0017-700e-8001-000000000005'::uuid, 'Parameter @description', 'description', 16, 'DbType.String', 4),
    ('01960000-0017-700e-8001-000000000006'::uuid, 'Parameter @required_permission', 'required_permission', 11, 'DbType.Int32', 5),
    ('01960000-0017-700e-8001-000000000007'::uuid, 'Parameter @created_at', 'created_at', 26, 'DbType.DateTime2', 6),
    ('01960000-0017-700e-8001-000000000008'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'DbType.DateTime2', 7)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_controller_upsert' AND t.db_type = 14;

-- 24. account_permission_controller_get_by_codes (db_type=14, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0018-700e-8000-000000000000'::uuid,
    'account_permission_controller_get_by_codes',
    'Get permission controllers by codes',
    NULL,
    $sql$SELECT * FROM acc_srv_account_permission_controller WHERE (',' || @codes || ',') LIKE ('%,' || code || ',%');$sql$,
    1,
    'AccountService.AccountPermissionService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_controller_get_by_codes' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0018-700e-8001-000000000001'::uuid, 'Parameter @codes', 'codes', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_controller_get_by_codes' AND t.db_type = 14;

-- 25. account_exception_controller_delete_old_version_by_host_code (db_type=14, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0019-700e-8000-000000000000'::uuid,
    'account_exception_controller_delete_old_version_by_host_code',
    'Delete outdated permission controllers for host_code',
    NULL,
    $sql$DELETE FROM acc_srv_account_permission_controller WHERE host_code = @host_code AND version_id <> @version_id;$sql$,
    1,
    'AccountService.AccountPermissionService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_delete_old_version_by_host_code' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0019-700e-8001-000000000001'::uuid, 'Parameter @host_code', 'host_code', 16, 'DbType.String', 0),
    ('01960000-0019-700e-8001-000000000002'::uuid, 'Parameter @version_id', 'version_id', 16, 'DbType.String', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_delete_old_version_by_host_code' AND t.db_type = 14;

-- 26. account_permission_exception_upsert (db_type=14, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001a-700e-8000-000000000000'::uuid,
    'account_permission_exception_upsert',
    'Upsert account permission exception',
    NULL,
    $sql$INSERT INTO acc_srv_account_permission_exception (acc_srv_account_id, acc_srv_account_permission_controller_code, access_permission, created_at, updated_at)
VALUES (@acc_srv_account_id, @acc_srv_account_permission_controller_code, @access_permission, COALESCE(@created_at, CURRENT_TIMESTAMP), COALESCE(@updated_at, CURRENT_TIMESTAMP))
ON CONFLICT (acc_srv_account_id, acc_srv_account_permission_controller_code) DO UPDATE SET access_permission=excluded.access_permission, updated_at=excluded.updated_at;$sql$,
    1,
    'AccountService.AccountPermissionService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_upsert' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001a-700e-8001-000000000001'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 16, 'DbType.String', 0),
    ('01960000-001a-700e-8001-000000000002'::uuid, 'Parameter @acc_srv_account_permission_controller_code', 'acc_srv_account_permission_controller_code', 16, 'DbType.String', 1),
    ('01960000-001a-700e-8001-000000000003'::uuid, 'Parameter @access_permission', 'access_permission', 11, 'DbType.Int32', 2),
    ('01960000-001a-700e-8001-000000000004'::uuid, 'Parameter @created_at', 'created_at', 26, 'DbType.DateTime2', 3),
    ('01960000-001a-700e-8001-000000000005'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'DbType.DateTime2', 4)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_exception_upsert' AND t.db_type = 14;

-- 27. account_exception_controller_get_by_account_id (db_type=14, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001b-700e-8000-000000000000'::uuid,
    'account_exception_controller_get_by_account_id',
    'Get permission exceptions by account_id',
    NULL,
    $sql$SELECT * FROM acc_srv_account_permission_exception WHERE acc_srv_account_id = @account_id;$sql$,
    1,
    'AccountService.AccountPermissionService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_get_by_account_id' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001b-700e-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_get_by_account_id' AND t.db_type = 14;

-- 28. account_exception_controller_get_by_account_id_and_controller_codes (db_type=14, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001c-700e-8000-000000000000'::uuid,
    'account_exception_controller_get_by_account_id_and_controller_codes',
    'Get permission exceptions by account_id and controller_codes',
    NULL,
    $sql$SELECT * FROM acc_srv_account_permission_exception WHERE acc_srv_account_id = @account_id AND (',' || @controller_codes || ',') LIKE ('%,' || acc_srv_account_permission_controller_code || ',%');$sql$,
    1,
    'AccountService.AccountPermissionService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_get_by_account_id_and_controller_codes' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001c-700e-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 16, 'DbType.String', 0),
    ('01960000-001c-700e-8001-000000000002'::uuid, 'Parameter @controller_codes', 'controller_codes', 16, 'DbType.String', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_get_by_account_id_and_controller_codes' AND t.db_type = 14;

-- 29. account_group_permission_get_list_code_by_group_ids (db_type=14, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001d-700e-8000-000000000000'::uuid,
    'account_group_permission_get_list_code_by_group_ids',
    'Get distinct permission controller codes by group_ids',
    NULL,
    $sql$SELECT acc_srv_account_group_id, acc_srv_account_permission_controller_code, access_permission, created_at, updated_at
FROM (
    SELECT e.*, ROW_NUMBER() OVER (PARTITION BY e.acc_srv_account_permission_controller_code ORDER BY e.created_at DESC) AS rn
    FROM acc_srv_account_group_permission_controller e
    WHERE (',' || @group_ids || ',') LIKE ('%,' || e.acc_srv_account_group_id || ',%')
) WHERE rn = 1;$sql$,
    1,
    'HCare.AccountService.PermissionControllerService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_permission_get_list_code_by_group_ids' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001d-700e-8001-000000000001'::uuid, 'Parameter @group_ids', 'group_ids', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_permission_get_list_code_by_group_ids' AND t.db_type = 14;

-- 30. account_login_info_to_hist (db_type=14, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001e-700e-8000-000000000000'::uuid,
    'account_login_info_to_hist',
    'Archive expired or logged-out login rows into login_hist',
    NULL,
    $sql$INSERT OR IGNORE INTO acc_srv_account_login_hist SELECT * FROM acc_srv_account_login WHERE token_status = 0 OR refresh_token_date < CURRENT_TIMESTAMP;
DELETE FROM acc_srv_account_login WHERE token_status = 0 OR refresh_token_date < CURRENT_TIMESTAMP;
UPDATE acc_srv_account_login SET last_sync_date = CURRENT_TIMESTAMP;$sql$,
    1,
    'AccountService.AuthenService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_to_hist' AND db_type = 14);

-- 31. account_permission_exception_delete_orphaned (db_type=14, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001f-700e-8000-000000000000'::uuid,
    'account_permission_exception_delete_orphaned',
    'Delete orphaned permission exception rows',
    NULL,
    $sql$DELETE FROM acc_srv_account_permission_exception
WHERE NOT EXISTS (SELECT 1 FROM acc_srv_account_permission_controller c WHERE c.code = acc_srv_account_permission_controller_code);$sql$,
    1,
    'AccountService.AccountPermissionService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_delete_orphaned' AND db_type = 14);

-- 32. account_permission_exception_reconcile (db_type=14, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0020-700e-8000-000000000000'::uuid,
    'account_permission_exception_reconcile',
    'Reconcile redundant permission exceptions matching controller bitmask',
    NULL,
    $sql$DELETE FROM acc_srv_account_permission_exception
WHERE EXISTS (
    SELECT 1 FROM acc_srv_account a, acc_srv_account_permission_controller c
    WHERE acc_srv_account_permission_exception.acc_srv_account_id = a.id
      AND acc_srv_account_permission_exception.acc_srv_account_permission_controller_code = c.code
      AND (',' || @controller_codes || ',') LIKE ('%,' || c.code || ',%')
      AND (
          ((COALESCE(a.permission, 0) & c.permission) <> 0 AND (c.required_permission IS NULL OR c.required_permission = 0 OR (COALESCE(a.permission, 0) & c.required_permission) <> 0) AND acc_srv_account_permission_exception.access_permission = @enable_access)
          OR
          (((COALESCE(a.permission, 0) & c.permission) = 0 OR (c.required_permission IS NOT NULL AND c.required_permission <> 0 AND (COALESCE(a.permission, 0) & c.required_permission) = 0)) AND acc_srv_account_permission_exception.access_permission = @disable_access)
      )
);$sql$,
    1,
    'AccountService.AccountPermissionService',
    14,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_reconcile' AND db_type = 14);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0020-700e-8001-000000000001'::uuid, 'Parameter @controller_codes', 'controller_codes', 16, 'DbType.String', 0),
    ('01960000-0020-700e-8001-000000000002'::uuid, 'Parameter @enable_access', 'enable_access', 11, 'DbType.Int32', 1),
    ('01960000-0020-700e-8001-000000000003'::uuid, 'Parameter @disable_access', 'disable_access', 11, 'DbType.Int32', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_exception_reconcile' AND t.db_type = 14;

-- 1. account_insert (db_type=15, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0001-700f-8000-000000000000'::uuid,
    'account_insert',
    'Insert new account record',
    NULL,
    $sql$INSERT INTO acc_srv_account (id, username, password, full_name, phone_number, avatar_url, permission, email, status, created_at, updated_at)
VALUES ($id, $username, $password, $full_name, $phone_number, $avatar_url, $permission, $email, $status, COALESCE($created_at, CURRENT_TIMESTAMP), COALESCE($updated_at, CURRENT_TIMESTAMP))
ON CONFLICT (id) DO UPDATE SET username=excluded.username, password=excluded.password, full_name=excluded.full_name, phone_number=excluded.phone_number, avatar_url=excluded.avatar_url, permission=excluded.permission, email=excluded.email, status=excluded.status, updated_at=excluded.updated_at;$sql$,
    1,
    'AccountService.AuthenticationService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_insert' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0001-700f-8001-000000000001'::uuid, 'Parameter @id', 'id', 16, 'DbType.String', 0),
    ('01960000-0001-700f-8001-000000000002'::uuid, 'Parameter @username', 'username', 16, 'DbType.String', 1),
    ('01960000-0001-700f-8001-000000000003'::uuid, 'Parameter @password', 'password', 16, 'DbType.String', 2),
    ('01960000-0001-700f-8001-000000000004'::uuid, 'Parameter @full_name', 'full_name', 16, 'DbType.String', 3),
    ('01960000-0001-700f-8001-000000000005'::uuid, 'Parameter @phone_number', 'phone_number', 16, 'DbType.String', 4),
    ('01960000-0001-700f-8001-000000000006'::uuid, 'Parameter @avatar_url', 'avatar_url', 16, 'DbType.String', 5),
    ('01960000-0001-700f-8001-000000000007'::uuid, 'Parameter @permission', 'permission', 11, 'DbType.Int32', 6),
    ('01960000-0001-700f-8001-000000000008'::uuid, 'Parameter @email', 'email', 16, 'DbType.String', 7),
    ('01960000-0001-700f-8001-000000000009'::uuid, 'Parameter @status', 'status', 11, 'DbType.Int32', 8),
    ('01960000-0001-700f-8001-00000000000a'::uuid, 'Parameter @created_at', 'created_at', 26, 'DbType.DateTime2', 9),
    ('01960000-0001-700f-8001-00000000000b'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'DbType.DateTime2', 10)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_insert' AND t.db_type = 15;

-- 2. account_get_by_id (db_type=15, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0002-700f-8000-000000000000'::uuid,
    'account_get_by_id',
    'Get account by primary id',
    NULL,
    $sql$SELECT * FROM acc_srv_account WHERE id = $id;$sql$,
    1,
    'AccountService.AuthenService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_id' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0002-700f-8001-000000000001'::uuid, 'Parameter @id', 'id', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_id' AND t.db_type = 15;

-- 3. account_get_by_ids (db_type=15, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0003-700f-8000-000000000000'::uuid,
    'account_get_by_ids',
    'Get accounts by list of ids',
    NULL,
    $sql$SELECT * FROM acc_srv_account WHERE (',' || $ids || ',') LIKE ('%,' || id || ',%');$sql$,
    1,
    'AccountService.AuthenService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_ids' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0003-700f-8001-000000000001'::uuid, 'Parameter @ids', 'ids', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_ids' AND t.db_type = 15;

-- 4. account_get_by_username_or_phone_number_or_email (db_type=15, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0004-700f-8000-000000000000'::uuid,
    'account_get_by_username_or_phone_number_or_email',
    'Get accounts matching username, phone_number, or email',
    NULL,
    $sql$SELECT * FROM acc_srv_account WHERE LOWER(username) = LOWER($username) OR LOWER(phone_number) = LOWER($phone_number) OR LOWER(email) = LOWER($email);$sql$,
    1,
    'AccountService.AuthenService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_username_or_phone_number_or_email' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0004-700f-8001-000000000001'::uuid, 'Parameter @username', 'username', 16, 'DbType.String', 0),
    ('01960000-0004-700f-8001-000000000002'::uuid, 'Parameter @phone_number', 'phone_number', 16, 'DbType.String', 1),
    ('01960000-0004-700f-8001-000000000003'::uuid, 'Parameter @email', 'email', 16, 'DbType.String', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_username_or_phone_number_or_email' AND t.db_type = 15;

-- 5. account_get_by_username_and_password (db_type=15, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0005-700f-8000-000000000000'::uuid,
    'account_get_by_username_and_password',
    'Authenticate account by username/phone and password',
    NULL,
    $sql$SELECT * FROM acc_srv_account WHERE (LOWER(username) = LOWER($username) OR phone_number = $username) AND password = $password;$sql$,
    1,
    'AccountService.AuthenService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_username_and_password' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0005-700f-8001-000000000001'::uuid, 'Parameter @username', 'username', 16, 'DbType.String', 0),
    ('01960000-0005-700f-8001-000000000002'::uuid, 'Parameter @password', 'password', 16, 'DbType.String', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_username_and_password' AND t.db_type = 15;

-- 6. account_update_status (db_type=15, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0006-700f-8000-000000000000'::uuid,
    'account_update_status',
    'Update account status',
    NULL,
    $sql$UPDATE acc_srv_account SET status = $status, updated_at = COALESCE($updated_at, CURRENT_TIMESTAMP) WHERE id = $id;$sql$,
    1,
    'AccountService.AccountService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_update_status' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0006-700f-8001-000000000001'::uuid, 'Parameter @id', 'id', 16, 'DbType.String', 0),
    ('01960000-0006-700f-8001-000000000002'::uuid, 'Parameter @status', 'status', 11, 'DbType.Int32', 1),
    ('01960000-0006-700f-8001-000000000003'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'DbType.DateTime2', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_update_status' AND t.db_type = 15;

-- 7. account_update_password (db_type=15, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0007-700f-8000-000000000000'::uuid,
    'account_update_password',
    'Update account password',
    NULL,
    $sql$UPDATE acc_srv_account SET password = $password, updated_at = COALESCE($updated_at, CURRENT_TIMESTAMP) WHERE id = $id;$sql$,
    1,
    'AccountService.AccountService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_update_password' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0007-700f-8001-000000000001'::uuid, 'Parameter @id', 'id', 16, 'DbType.String', 0),
    ('01960000-0007-700f-8001-000000000002'::uuid, 'Parameter @password', 'password', 16, 'DbType.String', 1),
    ('01960000-0007-700f-8001-000000000003'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'DbType.DateTime2', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_update_password' AND t.db_type = 15;

-- 8. account_search (db_type=15, access_mode=1)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0008-700f-8000-000000000000'::uuid,
    'account_search',
    'Search active accounts with keyword, permissions, and paging',
    NULL,
    $sql$WITH filtered AS (
    SELECT a.*
    FROM acc_srv_account a
    WHERE ($keyword IS NULL OR LOWER(a.username) LIKE '%' || LOWER($keyword) || '%' OR LOWER(a.full_name) LIKE '%' || LOWER($keyword) || '%')
      AND ($permissions IS NULL OR $permissions = '' OR (',' || $permissions || ',') LIKE ('%,' || CAST(a.permission AS VARCHAR) || ',%'))
      AND a.status <> 0
)
SELECT f.*, (SELECT COUNT(*) FROM filtered) AS total_row
FROM filtered f
ORDER BY f.created_at
LIMIT $page_size OFFSET ($page_index * $page_size);$sql$,
    1,
    'AccountService.AccountService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_search' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0008-700f-8001-000000000001'::uuid, 'Parameter @keyword', 'keyword', 16, 'DbType.String', 0),
    ('01960000-0008-700f-8001-000000000002'::uuid, 'Parameter @permissions', 'permissions', 16, 'DbType.String', 1),
    ('01960000-0008-700f-8001-000000000003'::uuid, 'Parameter @page_size', 'page_size', 11, 'DbType.Int32', 2),
    ('01960000-0008-700f-8001-000000000004'::uuid, 'Parameter @page_index', 'page_index', 11, 'DbType.Int32', 3)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_search' AND t.db_type = 15;

-- 9. account_info_upsert (db_type=15, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0009-700f-8000-000000000000'::uuid,
    'account_info_upsert',
    'Upsert account profile info',
    NULL,
    $sql$INSERT INTO acc_srv_account_info (id, acc_srv_account_id, full_name, date_of_birth, gender, occupation, marital_status, bio, website, social_links, identification_number, passport_number, tax_code, company_name, company_address, status, current_lang_code, created_at, updated_at)
VALUES ($id, $acc_srv_account_id, $full_name, $date_of_birth, $gender, $occupation, $marital_status, $bio, $website, $social_links, $identification_number, $passport_number, $tax_code, $company_name, $company_address, $status, $current_lang_code, COALESCE($created_at, CURRENT_TIMESTAMP), COALESCE($updated_at, CURRENT_TIMESTAMP))
ON CONFLICT (id) DO UPDATE SET full_name=excluded.full_name, date_of_birth=excluded.date_of_birth, gender=excluded.gender, occupation=excluded.occupation, marital_status=excluded.marital_status, bio=excluded.bio, website=excluded.website, social_links=excluded.social_links, identification_number=excluded.identification_number, passport_number=excluded.passport_number, tax_code=excluded.tax_code, company_name=excluded.company_name, company_address=excluded.company_address, status=excluded.status, current_lang_code=excluded.current_lang_code, updated_at=excluded.updated_at;$sql$,
    1,
    'AccountService.AccountInfoService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_upsert' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0009-700f-8001-000000000001'::uuid, 'Parameter @id', 'id', 16, 'DbType.String', 0),
    ('01960000-0009-700f-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 16, 'DbType.String', 1),
    ('01960000-0009-700f-8001-000000000003'::uuid, 'Parameter @full_name', 'full_name', 16, 'DbType.String', 2),
    ('01960000-0009-700f-8001-000000000004'::uuid, 'Parameter @date_of_birth', 'date_of_birth', 5, 'DbType.Date', 3),
    ('01960000-0009-700f-8001-000000000005'::uuid, 'Parameter @gender', 'gender', 11, 'DbType.Int32', 4),
    ('01960000-0009-700f-8001-000000000006'::uuid, 'Parameter @occupation', 'occupation', 16, 'DbType.String', 5),
    ('01960000-0009-700f-8001-000000000007'::uuid, 'Parameter @marital_status', 'marital_status', 16, 'DbType.String', 6),
    ('01960000-0009-700f-8001-000000000008'::uuid, 'Parameter @bio', 'bio', 16, 'DbType.String', 7),
    ('01960000-0009-700f-8001-000000000009'::uuid, 'Parameter @website', 'website', 16, 'DbType.String', 8),
    ('01960000-0009-700f-8001-00000000000a'::uuid, 'Parameter @social_links', 'social_links', 16, 'DbType.String', 9),
    ('01960000-0009-700f-8001-00000000000b'::uuid, 'Parameter @identification_number', 'identification_number', 16, 'DbType.String', 10),
    ('01960000-0009-700f-8001-00000000000c'::uuid, 'Parameter @passport_number', 'passport_number', 16, 'DbType.String', 11),
    ('01960000-0009-700f-8001-00000000000d'::uuid, 'Parameter @tax_code', 'tax_code', 16, 'DbType.String', 12),
    ('01960000-0009-700f-8001-00000000000e'::uuid, 'Parameter @company_name', 'company_name', 16, 'DbType.String', 13),
    ('01960000-0009-700f-8001-00000000000f'::uuid, 'Parameter @company_address', 'company_address', 16, 'DbType.String', 14),
    ('01960000-0009-700f-8001-000000000010'::uuid, 'Parameter @status', 'status', 11, 'DbType.Int32', 15),
    ('01960000-0009-700f-8001-000000000011'::uuid, 'Parameter @current_lang_code', 'current_lang_code', 16, 'DbType.String', 16),
    ('01960000-0009-700f-8001-000000000012'::uuid, 'Parameter @created_at', 'created_at', 26, 'DbType.DateTime2', 17),
    ('01960000-0009-700f-8001-000000000013'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'DbType.DateTime2', 18)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_upsert' AND t.db_type = 15;

-- 10. account_info_active_get_by_id (db_type=15, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000a-700f-8000-000000000000'::uuid,
    'account_info_active_get_by_id',
    'Get active account info by account id',
    NULL,
    $sql$SELECT * FROM acc_srv_account_info WHERE acc_srv_account_id = $account_id AND status = 1;$sql$,
    1,
    'AccountService.AuthenService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_active_get_by_id' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000a-700f-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_active_get_by_id' AND t.db_type = 15;

-- 11. account_info_active_get_by_ids (db_type=15, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000b-700f-8000-000000000000'::uuid,
    'account_info_active_get_by_ids',
    'Get active account info by account ids',
    NULL,
    $sql$SELECT * FROM acc_srv_account_info WHERE (',' || $account_ids || ',') LIKE ('%,' || acc_srv_account_id || ',%') AND status = 1;$sql$,
    1,
    'HCare.AccountService.AuthenticationService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_active_get_by_ids' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000b-700f-8001-000000000001'::uuid, 'Parameter @account_ids', 'account_ids', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_active_get_by_ids' AND t.db_type = 15;

-- 12. account_address_upsert (db_type=15, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000c-700f-8000-000000000000'::uuid,
    'account_address_upsert',
    'Upsert account address',
    NULL,
    $sql$INSERT INTO acc_srv_account_address (id, acc_srv_account_id, country_id, province_id, district_id, ward_id, address_line, address_type, province_code, created_at, updated_at)
VALUES ($id, $acc_srv_account_id, $country_id, $province_id, $district_id, $ward_id, $address_line, $address_type, $province_code, COALESCE($created_at, CURRENT_TIMESTAMP), COALESCE($updated_at, CURRENT_TIMESTAMP))
ON CONFLICT (id) DO UPDATE SET country_id=excluded.country_id, province_id=excluded.province_id, district_id=excluded.district_id, ward_id=excluded.ward_id, address_line=excluded.address_line, address_type=excluded.address_type, province_code=excluded.province_code, updated_at=excluded.updated_at;$sql$,
    1,
    'AccountService.AccountInfoService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_address_upsert' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000c-700f-8001-000000000001'::uuid, 'Parameter @id', 'id', 16, 'DbType.String', 0),
    ('01960000-000c-700f-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 16, 'DbType.String', 1),
    ('01960000-000c-700f-8001-000000000003'::uuid, 'Parameter @country_id', 'country_id', 16, 'DbType.String', 2),
    ('01960000-000c-700f-8001-000000000004'::uuid, 'Parameter @province_id', 'province_id', 16, 'DbType.String', 3),
    ('01960000-000c-700f-8001-000000000005'::uuid, 'Parameter @district_id', 'district_id', 16, 'DbType.String', 4),
    ('01960000-000c-700f-8001-000000000006'::uuid, 'Parameter @ward_id', 'ward_id', 16, 'DbType.String', 5),
    ('01960000-000c-700f-8001-000000000007'::uuid, 'Parameter @address_line', 'address_line', 16, 'DbType.String', 6),
    ('01960000-000c-700f-8001-000000000008'::uuid, 'Parameter @address_type', 'address_type', 11, 'DbType.Int32', 7),
    ('01960000-000c-700f-8001-000000000009'::uuid, 'Parameter @province_code', 'province_code', 16, 'DbType.String', 8),
    ('01960000-000c-700f-8001-00000000000a'::uuid, 'Parameter @created_at', 'created_at', 26, 'DbType.DateTime2', 9),
    ('01960000-000c-700f-8001-00000000000b'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'DbType.DateTime2', 10)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_address_upsert' AND t.db_type = 15;

-- 13. account_addresses_get_by_ids (db_type=15, access_mode=1)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000d-700f-8000-000000000000'::uuid,
    'account_addresses_get_by_ids',
    'Get account addresses by address ids',
    NULL,
    $sql$SELECT * FROM acc_srv_account_address WHERE (',' || $ids || ',') LIKE ('%,' || id || ',%');$sql$,
    1,
    'HCare.AccountService.AccountInfoService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_addresses_get_by_ids' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000d-700f-8001-000000000001'::uuid, 'Parameter @ids', 'ids', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_addresses_get_by_ids' AND t.db_type = 15;

-- 14. account_addresses_default_get_by_account_ids (db_type=15, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000e-700f-8000-000000000000'::uuid,
    'account_addresses_default_get_by_account_ids',
    'Get default addresses by account ids',
    NULL,
    $sql$SELECT * FROM acc_srv_account_address WHERE (',' || $account_ids || ',') LIKE ('%,' || acc_srv_account_id || ',%') AND address_type = 1;$sql$,
    1,
    'HCare.AccountService.AuthenticationService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_addresses_default_get_by_account_ids' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000e-700f-8001-000000000001'::uuid, 'Parameter @account_ids', 'account_ids', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_addresses_default_get_by_account_ids' AND t.db_type = 15;

-- 15. account_login_upsert (db_type=15, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000f-700f-8000-000000000000'::uuid,
    'account_login_upsert',
    'Upsert active login session',
    NULL,
    $sql$INSERT INTO acc_srv_account_login (id, acc_srv_account_id, username, password, auth_type, login_type, full_name, phone_number, device_id, token, refresh_token, permission, session_id, minute_expire, token_status, avatar_url, email, refresh_token_date, last_sync_date, created_at, updated_at)
VALUES ($id, $acc_srv_account_id, $username, $password, $auth_type, $login_type, $full_name, $phone_number, $device_id, $token, $refresh_token, $permission, $session_id, $minute_expire, $token_status, $avatar_url, $email, $refresh_token_date, COALESCE($last_sync_date, CURRENT_TIMESTAMP), COALESCE($created_at, CURRENT_TIMESTAMP), COALESCE($updated_at, CURRENT_TIMESTAMP))
ON CONFLICT (id) DO UPDATE SET token=excluded.token, refresh_token=excluded.refresh_token, permission=excluded.permission, minute_expire=excluded.minute_expire, token_status=excluded.token_status, refresh_token_date=excluded.refresh_token_date, last_sync_date=excluded.last_sync_date, updated_at=excluded.updated_at;$sql$,
    1,
    'AccountService.AuthenService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_upsert' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000f-700f-8001-000000000001'::uuid, 'Parameter @id', 'id', 16, 'DbType.String', 0),
    ('01960000-000f-700f-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 16, 'DbType.String', 1),
    ('01960000-000f-700f-8001-000000000003'::uuid, 'Parameter @username', 'username', 16, 'DbType.String', 2),
    ('01960000-000f-700f-8001-000000000004'::uuid, 'Parameter @password', 'password', 16, 'DbType.String', 3),
    ('01960000-000f-700f-8001-000000000005'::uuid, 'Parameter @auth_type', 'auth_type', 11, 'DbType.Int32', 4),
    ('01960000-000f-700f-8001-000000000006'::uuid, 'Parameter @login_type', 'login_type', 11, 'DbType.Int32', 5),
    ('01960000-000f-700f-8001-000000000007'::uuid, 'Parameter @full_name', 'full_name', 16, 'DbType.String', 6),
    ('01960000-000f-700f-8001-000000000008'::uuid, 'Parameter @phone_number', 'phone_number', 16, 'DbType.String', 7),
    ('01960000-000f-700f-8001-000000000009'::uuid, 'Parameter @device_id', 'device_id', 16, 'DbType.String', 8),
    ('01960000-000f-700f-8001-00000000000a'::uuid, 'Parameter @token', 'token', 16, 'DbType.String', 9),
    ('01960000-000f-700f-8001-00000000000b'::uuid, 'Parameter @refresh_token', 'refresh_token', 16, 'DbType.String', 10),
    ('01960000-000f-700f-8001-00000000000c'::uuid, 'Parameter @permission', 'permission', 11, 'DbType.Int32', 11),
    ('01960000-000f-700f-8001-00000000000d'::uuid, 'Parameter @session_id', 'session_id', 16, 'DbType.String', 12),
    ('01960000-000f-700f-8001-00000000000e'::uuid, 'Parameter @minute_expire', 'minute_expire', 11, 'DbType.Int32', 13),
    ('01960000-000f-700f-8001-00000000000f'::uuid, 'Parameter @token_status', 'token_status', 11, 'DbType.Int32', 14),
    ('01960000-000f-700f-8001-000000000010'::uuid, 'Parameter @avatar_url', 'avatar_url', 16, 'DbType.String', 15),
    ('01960000-000f-700f-8001-000000000011'::uuid, 'Parameter @email', 'email', 16, 'DbType.String', 16),
    ('01960000-000f-700f-8001-000000000012'::uuid, 'Parameter @refresh_token_date', 'refresh_token_date', 26, 'DbType.DateTime2', 17),
    ('01960000-000f-700f-8001-000000000013'::uuid, 'Parameter @last_sync_date', 'last_sync_date', 26, 'DbType.DateTime2', 18),
    ('01960000-000f-700f-8001-000000000014'::uuid, 'Parameter @created_at', 'created_at', 26, 'DbType.DateTime2', 19),
    ('01960000-000f-700f-8001-000000000015'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'DbType.DateTime2', 20)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_upsert' AND t.db_type = 15;

-- 16. account_login_info_get_by_session_id (db_type=15, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0010-700f-8000-000000000000'::uuid,
    'account_login_info_get_by_session_id',
    'Get login session by session_id',
    NULL,
    $sql$SELECT * FROM acc_srv_account_login WHERE session_id = $session_id;$sql$,
    1,
    'AccountService.AuthenService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_get_by_session_id' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0010-700f-8001-000000000001'::uuid, 'Parameter @session_id', 'session_id', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_info_get_by_session_id' AND t.db_type = 15;

-- 17. account_login_info_get_by_refresh_token (db_type=15, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0011-700f-8000-000000000000'::uuid,
    'account_login_info_get_by_refresh_token',
    'Get login session by refresh_token',
    NULL,
    $sql$SELECT * FROM acc_srv_account_login WHERE refresh_token = $refresh_token;$sql$,
    1,
    'AccountService.AuthenService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_get_by_refresh_token' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0011-700f-8001-000000000001'::uuid, 'Parameter @refresh_token', 'refresh_token', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_info_get_by_refresh_token' AND t.db_type = 15;

-- 18. account_login_logout_by_session_id (db_type=15, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0012-700f-8000-000000000000'::uuid,
    'account_login_logout_by_session_id',
    'Invalidate login session by session_id',
    NULL,
    $sql$UPDATE acc_srv_account_login SET token_status = 0, updated_at = COALESCE($updated_at, CURRENT_TIMESTAMP) WHERE session_id = $session_id;$sql$,
    1,
    'AccountService.AuthenService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_logout_by_session_id' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0012-700f-8001-000000000001'::uuid, 'Parameter @session_id', 'session_id', 16, 'DbType.String', 0),
    ('01960000-0012-700f-8001-000000000002'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'DbType.DateTime2', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_logout_by_session_id' AND t.db_type = 15;

-- 19. account_login_hist_insert (db_type=15, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0013-700f-8000-000000000000'::uuid,
    'account_login_hist_insert',
    'Insert login history record',
    NULL,
    $sql$INSERT INTO acc_srv_account_login_hist (id, acc_srv_account_id, username, password, auth_type, login_type, full_name, phone_number, device_id, token, refresh_token, permission, session_id, minute_expire, token_status, avatar_url, email, refresh_token_date, last_sync_date, created_at, updated_at)
SELECT $id, $acc_srv_account_id, $username, $password, $auth_type, $login_type, $full_name, $phone_number, $device_id, $token, $refresh_token, $permission, $session_id, $minute_expire, $token_status, $avatar_url, $email, $refresh_token_date, COALESCE($last_sync_date, CURRENT_TIMESTAMP), COALESCE($created_at, CURRENT_TIMESTAMP), COALESCE($updated_at, CURRENT_TIMESTAMP)
WHERE NOT EXISTS (SELECT 1 FROM acc_srv_account_login_hist h WHERE h.id = $id);$sql$,
    1,
    'AccountService.AuthenService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_hist_insert' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0013-700f-8001-000000000001'::uuid, 'Parameter @id', 'id', 16, 'DbType.String', 0),
    ('01960000-0013-700f-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 16, 'DbType.String', 1),
    ('01960000-0013-700f-8001-000000000003'::uuid, 'Parameter @username', 'username', 16, 'DbType.String', 2),
    ('01960000-0013-700f-8001-000000000004'::uuid, 'Parameter @password', 'password', 16, 'DbType.String', 3),
    ('01960000-0013-700f-8001-000000000005'::uuid, 'Parameter @auth_type', 'auth_type', 11, 'DbType.Int32', 4),
    ('01960000-0013-700f-8001-000000000006'::uuid, 'Parameter @login_type', 'login_type', 11, 'DbType.Int32', 5),
    ('01960000-0013-700f-8001-000000000007'::uuid, 'Parameter @full_name', 'full_name', 16, 'DbType.String', 6),
    ('01960000-0013-700f-8001-000000000008'::uuid, 'Parameter @phone_number', 'phone_number', 16, 'DbType.String', 7),
    ('01960000-0013-700f-8001-000000000009'::uuid, 'Parameter @device_id', 'device_id', 16, 'DbType.String', 8),
    ('01960000-0013-700f-8001-00000000000a'::uuid, 'Parameter @token', 'token', 16, 'DbType.String', 9),
    ('01960000-0013-700f-8001-00000000000b'::uuid, 'Parameter @refresh_token', 'refresh_token', 16, 'DbType.String', 10),
    ('01960000-0013-700f-8001-00000000000c'::uuid, 'Parameter @permission', 'permission', 11, 'DbType.Int32', 11),
    ('01960000-0013-700f-8001-00000000000d'::uuid, 'Parameter @session_id', 'session_id', 16, 'DbType.String', 12),
    ('01960000-0013-700f-8001-00000000000e'::uuid, 'Parameter @minute_expire', 'minute_expire', 11, 'DbType.Int32', 13),
    ('01960000-0013-700f-8001-00000000000f'::uuid, 'Parameter @token_status', 'token_status', 11, 'DbType.Int32', 14),
    ('01960000-0013-700f-8001-000000000010'::uuid, 'Parameter @avatar_url', 'avatar_url', 16, 'DbType.String', 15),
    ('01960000-0013-700f-8001-000000000011'::uuid, 'Parameter @email', 'email', 16, 'DbType.String', 16),
    ('01960000-0013-700f-8001-000000000012'::uuid, 'Parameter @refresh_token_date', 'refresh_token_date', 26, 'DbType.DateTime2', 17),
    ('01960000-0013-700f-8001-000000000013'::uuid, 'Parameter @last_sync_date', 'last_sync_date', 26, 'DbType.DateTime2', 18),
    ('01960000-0013-700f-8001-000000000014'::uuid, 'Parameter @created_at', 'created_at', 26, 'DbType.DateTime2', 19),
    ('01960000-0013-700f-8001-000000000015'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'DbType.DateTime2', 20)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_hist_insert' AND t.db_type = 15;

-- 20. account_group_upsert (db_type=15, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0014-700f-8000-000000000000'::uuid,
    'account_group_upsert',
    'Upsert account group membership',
    NULL,
    $sql$INSERT INTO acc_srv_account_group (id, acc_srv_account_leader_id, acc_srv_account_member, group_name, group_type, created_at, updated_at)
VALUES ($id, $acc_srv_account_leader_id, $acc_srv_account_member, $group_name, $group_type, COALESCE($created_at, CURRENT_TIMESTAMP), COALESCE($updated_at, CURRENT_TIMESTAMP))
ON CONFLICT (id, acc_srv_account_leader_id, acc_srv_account_member) DO UPDATE SET group_name=excluded.group_name, group_type=excluded.group_type, updated_at=excluded.updated_at;$sql$,
    1,
    'AccountService.AccountGroupService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_upsert' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0014-700f-8001-000000000001'::uuid, 'Parameter @id', 'id', 16, 'DbType.String', 0),
    ('01960000-0014-700f-8001-000000000002'::uuid, 'Parameter @acc_srv_account_leader_id', 'acc_srv_account_leader_id', 16, 'DbType.String', 1),
    ('01960000-0014-700f-8001-000000000003'::uuid, 'Parameter @acc_srv_account_member', 'acc_srv_account_member', 16, 'DbType.String', 2),
    ('01960000-0014-700f-8001-000000000004'::uuid, 'Parameter @group_name', 'group_name', 16, 'DbType.String', 3),
    ('01960000-0014-700f-8001-000000000005'::uuid, 'Parameter @group_type', 'group_type', 11, 'DbType.Int32', 4),
    ('01960000-0014-700f-8001-000000000006'::uuid, 'Parameter @created_at', 'created_at', 26, 'DbType.DateTime2', 5),
    ('01960000-0014-700f-8001-000000000007'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'DbType.DateTime2', 6)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_upsert' AND t.db_type = 15;

-- 21. account_group_get_by_group_ids (db_type=15, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0015-700f-8000-000000000000'::uuid,
    'account_group_get_by_group_ids',
    'Get account groups by group_ids with paging',
    NULL,
    $sql$SELECT * FROM acc_srv_account_group WHERE (',' || $group_ids || ',') LIKE ('%,' || id || ',%') ORDER BY id, created_at LIMIT $page_size OFFSET ($page_index * $page_size);$sql$,
    1,
    'AccountService.AccountGroupService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_get_by_group_ids' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0015-700f-8001-000000000001'::uuid, 'Parameter @group_ids', 'group_ids', 16, 'DbType.String', 0),
    ('01960000-0015-700f-8001-000000000002'::uuid, 'Parameter @page_size', 'page_size', 11, 'DbType.Int32', 1),
    ('01960000-0015-700f-8001-000000000003'::uuid, 'Parameter @page_index', 'page_index', 11, 'DbType.Int32', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_get_by_group_ids' AND t.db_type = 15;

-- 22. account_group_delete_member (db_type=15, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0016-700f-8000-000000000000'::uuid,
    'account_group_delete_member',
    'Delete account group member or group entry',
    NULL,
    $sql$DELETE FROM acc_srv_account_group WHERE id = $id AND acc_srv_account_leader_id = $acc_srv_account_leader_id AND acc_srv_account_member = $acc_srv_account_member;$sql$,
    1,
    'AccountService.AccountGroupService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_delete_member' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0016-700f-8001-000000000001'::uuid, 'Parameter @id', 'id', 16, 'DbType.String', 0),
    ('01960000-0016-700f-8001-000000000002'::uuid, 'Parameter @acc_srv_account_leader_id', 'acc_srv_account_leader_id', 16, 'DbType.String', 1),
    ('01960000-0016-700f-8001-000000000003'::uuid, 'Parameter @acc_srv_account_member', 'acc_srv_account_member', 16, 'DbType.String', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_delete_member' AND t.db_type = 15;

-- 23. account_permission_controller_upsert (db_type=15, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0017-700f-8000-000000000000'::uuid,
    'account_permission_controller_upsert',
    'Upsert permission controller metadata',
    NULL,
    $sql$INSERT INTO acc_srv_account_permission_controller (host_code, version_id, code, permission, description, required_permission, created_at, updated_at)
VALUES ($host_code, $version_id, $code, $permission, $description, $required_permission, COALESCE($created_at, CURRENT_TIMESTAMP), COALESCE($updated_at, CURRENT_TIMESTAMP))
ON CONFLICT (host_code, code) DO UPDATE SET version_id=excluded.version_id, permission=excluded.permission, description=excluded.description, required_permission=excluded.required_permission, updated_at=excluded.updated_at;$sql$,
    1,
    'AccountService.AccountPermissionService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_controller_upsert' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0017-700f-8001-000000000001'::uuid, 'Parameter @host_code', 'host_code', 16, 'DbType.String', 0),
    ('01960000-0017-700f-8001-000000000002'::uuid, 'Parameter @version_id', 'version_id', 16, 'DbType.String', 1),
    ('01960000-0017-700f-8001-000000000003'::uuid, 'Parameter @code', 'code', 16, 'DbType.String', 2),
    ('01960000-0017-700f-8001-000000000004'::uuid, 'Parameter @permission', 'permission', 11, 'DbType.Int32', 3),
    ('01960000-0017-700f-8001-000000000005'::uuid, 'Parameter @description', 'description', 16, 'DbType.String', 4),
    ('01960000-0017-700f-8001-000000000006'::uuid, 'Parameter @required_permission', 'required_permission', 11, 'DbType.Int32', 5),
    ('01960000-0017-700f-8001-000000000007'::uuid, 'Parameter @created_at', 'created_at', 26, 'DbType.DateTime2', 6),
    ('01960000-0017-700f-8001-000000000008'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'DbType.DateTime2', 7)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_controller_upsert' AND t.db_type = 15;

-- 24. account_permission_controller_get_by_codes (db_type=15, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0018-700f-8000-000000000000'::uuid,
    'account_permission_controller_get_by_codes',
    'Get permission controllers by codes',
    NULL,
    $sql$SELECT * FROM acc_srv_account_permission_controller WHERE (',' || $codes || ',') LIKE ('%,' || code || ',%');$sql$,
    1,
    'AccountService.AccountPermissionService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_controller_get_by_codes' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0018-700f-8001-000000000001'::uuid, 'Parameter @codes', 'codes', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_controller_get_by_codes' AND t.db_type = 15;

-- 25. account_exception_controller_delete_old_version_by_host_code (db_type=15, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0019-700f-8000-000000000000'::uuid,
    'account_exception_controller_delete_old_version_by_host_code',
    'Delete outdated permission controllers for host_code',
    NULL,
    $sql$DELETE FROM acc_srv_account_permission_controller WHERE host_code = $host_code AND version_id <> $version_id;$sql$,
    1,
    'AccountService.AccountPermissionService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_delete_old_version_by_host_code' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0019-700f-8001-000000000001'::uuid, 'Parameter @host_code', 'host_code', 16, 'DbType.String', 0),
    ('01960000-0019-700f-8001-000000000002'::uuid, 'Parameter @version_id', 'version_id', 16, 'DbType.String', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_delete_old_version_by_host_code' AND t.db_type = 15;

-- 26. account_permission_exception_upsert (db_type=15, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001a-700f-8000-000000000000'::uuid,
    'account_permission_exception_upsert',
    'Upsert account permission exception',
    NULL,
    $sql$INSERT INTO acc_srv_account_permission_exception (acc_srv_account_id, acc_srv_account_permission_controller_code, access_permission, created_at, updated_at)
VALUES ($acc_srv_account_id, $acc_srv_account_permission_controller_code, $access_permission, COALESCE($created_at, CURRENT_TIMESTAMP), COALESCE($updated_at, CURRENT_TIMESTAMP))
ON CONFLICT (acc_srv_account_id, acc_srv_account_permission_controller_code) DO UPDATE SET access_permission=excluded.access_permission, updated_at=excluded.updated_at;$sql$,
    1,
    'AccountService.AccountPermissionService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_upsert' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001a-700f-8001-000000000001'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 16, 'DbType.String', 0),
    ('01960000-001a-700f-8001-000000000002'::uuid, 'Parameter @acc_srv_account_permission_controller_code', 'acc_srv_account_permission_controller_code', 16, 'DbType.String', 1),
    ('01960000-001a-700f-8001-000000000003'::uuid, 'Parameter @access_permission', 'access_permission', 11, 'DbType.Int32', 2),
    ('01960000-001a-700f-8001-000000000004'::uuid, 'Parameter @created_at', 'created_at', 26, 'DbType.DateTime2', 3),
    ('01960000-001a-700f-8001-000000000005'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'DbType.DateTime2', 4)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_exception_upsert' AND t.db_type = 15;

-- 27. account_exception_controller_get_by_account_id (db_type=15, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001b-700f-8000-000000000000'::uuid,
    'account_exception_controller_get_by_account_id',
    'Get permission exceptions by account_id',
    NULL,
    $sql$SELECT * FROM acc_srv_account_permission_exception WHERE acc_srv_account_id = $account_id;$sql$,
    1,
    'AccountService.AccountPermissionService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_get_by_account_id' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001b-700f-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_get_by_account_id' AND t.db_type = 15;

-- 28. account_exception_controller_get_by_account_id_and_controller_codes (db_type=15, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001c-700f-8000-000000000000'::uuid,
    'account_exception_controller_get_by_account_id_and_controller_codes',
    'Get permission exceptions by account_id and controller_codes',
    NULL,
    $sql$SELECT * FROM acc_srv_account_permission_exception WHERE acc_srv_account_id = $account_id AND (',' || $controller_codes || ',') LIKE ('%,' || acc_srv_account_permission_controller_code || ',%');$sql$,
    1,
    'AccountService.AccountPermissionService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_get_by_account_id_and_controller_codes' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001c-700f-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 16, 'DbType.String', 0),
    ('01960000-001c-700f-8001-000000000002'::uuid, 'Parameter @controller_codes', 'controller_codes', 16, 'DbType.String', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_get_by_account_id_and_controller_codes' AND t.db_type = 15;

-- 29. account_group_permission_get_list_code_by_group_ids (db_type=15, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001d-700f-8000-000000000000'::uuid,
    'account_group_permission_get_list_code_by_group_ids',
    'Get distinct permission controller codes by group_ids',
    NULL,
    $sql$SELECT acc_srv_account_group_id, acc_srv_account_permission_controller_code, access_permission, created_at, updated_at
FROM (
    SELECT e.*, ROW_NUMBER() OVER (PARTITION BY e.acc_srv_account_permission_controller_code ORDER BY e.created_at DESC) AS rn
    FROM acc_srv_account_group_permission_controller e
    WHERE (',' || $group_ids || ',') LIKE ('%,' || CAST(e.acc_srv_account_group_id AS VARCHAR) || ',%')
) sub WHERE rn = 1;$sql$,
    1,
    'HCare.AccountService.PermissionControllerService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_permission_get_list_code_by_group_ids' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001d-700f-8001-000000000001'::uuid, 'Parameter @group_ids', 'group_ids', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_permission_get_list_code_by_group_ids' AND t.db_type = 15;

-- 30. account_login_info_to_hist (db_type=15, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001e-700f-8000-000000000000'::uuid,
    'account_login_info_to_hist',
    'Archive expired or logged-out login rows into login_hist',
    NULL,
    $sql$INSERT INTO acc_srv_account_login_hist SELECT * FROM acc_srv_account_login WHERE token_status = 0 OR refresh_token_date < CURRENT_TIMESTAMP;
DELETE FROM acc_srv_account_login WHERE token_status = 0 OR refresh_token_date < CURRENT_TIMESTAMP;
UPDATE acc_srv_account_login SET last_sync_date = CURRENT_TIMESTAMP;$sql$,
    1,
    'AccountService.AuthenService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_to_hist' AND db_type = 15);

-- 31. account_permission_exception_delete_orphaned (db_type=15, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001f-700f-8000-000000000000'::uuid,
    'account_permission_exception_delete_orphaned',
    'Delete orphaned permission exception rows',
    NULL,
    $sql$DELETE FROM acc_srv_account_permission_exception
WHERE NOT EXISTS (SELECT 1 FROM acc_srv_account_permission_controller c WHERE c.code = acc_srv_account_permission_controller_code);$sql$,
    1,
    'AccountService.AccountPermissionService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_delete_orphaned' AND db_type = 15);

-- 32. account_permission_exception_reconcile (db_type=15, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0020-700f-8000-000000000000'::uuid,
    'account_permission_exception_reconcile',
    'Reconcile redundant permission exceptions matching controller bitmask',
    NULL,
    $sql$DELETE FROM acc_srv_account_permission_exception
WHERE EXISTS (
    SELECT 1 FROM acc_srv_account a, acc_srv_account_permission_controller c
    WHERE acc_srv_account_permission_exception.acc_srv_account_id = a.id
      AND acc_srv_account_permission_exception.acc_srv_account_permission_controller_code = c.code
      AND (',' || $controller_codes || ',') LIKE ('%,' || c.code || ',%')
      AND (
          ((COALESCE(a.permission, 0) & c.permission) <> 0 AND (c.required_permission IS NULL OR c.required_permission = 0 OR (COALESCE(a.permission, 0) & c.required_permission) <> 0) AND acc_srv_account_permission_exception.access_permission = $enable_access)
          OR
          (((COALESCE(a.permission, 0) & c.permission) = 0 OR (c.required_permission IS NOT NULL AND c.required_permission <> 0 AND (COALESCE(a.permission, 0) & c.required_permission) = 0)) AND acc_srv_account_permission_exception.access_permission = $disable_access)
      )
);$sql$,
    1,
    'AccountService.AccountPermissionService',
    15,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_reconcile' AND db_type = 15);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0020-700f-8001-000000000001'::uuid, 'Parameter @controller_codes', 'controller_codes', 16, 'DbType.String', 0),
    ('01960000-0020-700f-8001-000000000002'::uuid, 'Parameter @enable_access', 'enable_access', 11, 'DbType.Int32', 1),
    ('01960000-0020-700f-8001-000000000003'::uuid, 'Parameter @disable_access', 'disable_access', 11, 'DbType.Int32', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_exception_reconcile' AND t.db_type = 15;

COMMIT;

