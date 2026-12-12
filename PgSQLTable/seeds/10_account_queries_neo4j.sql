-- Seed all 32 Account operations for EDb.Neo4J (11)
BEGIN;

-- 1. account_insert (db_type=11, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0001-700b-8000-000000000000'::uuid,
    'account_insert',
    'Insert new account record',
    NULL,
    $sql$MERGE (a:Account {id: $id})
SET a.username = $username, a.password = $password, a.full_name = $full_name, a.phone_number = $phone_number,
    a.avatar_url = $avatar_url, a.permission = $permission, a.email = $email, a.status = $status,
    a.created_at = coalesce($created_at, datetime()), a.updated_at = coalesce($updated_at, datetime())
RETURN a.id AS id$sql$,
    1,
    'AccountService.AuthenticationService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_insert' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0001-700b-8001-000000000001'::uuid, 'Parameter @id', 'id', 9, 'DbType.Guid', 0),
    ('01960000-0001-700b-8001-000000000002'::uuid, 'Parameter @username', 'username', 16, 'DbType.String', 1),
    ('01960000-0001-700b-8001-000000000003'::uuid, 'Parameter @password', 'password', 16, 'DbType.String', 2),
    ('01960000-0001-700b-8001-000000000004'::uuid, 'Parameter @full_name', 'full_name', 16, 'DbType.String', 3),
    ('01960000-0001-700b-8001-000000000005'::uuid, 'Parameter @phone_number', 'phone_number', 16, 'DbType.String', 4),
    ('01960000-0001-700b-8001-000000000006'::uuid, 'Parameter @avatar_url', 'avatar_url', 16, 'DbType.String', 5),
    ('01960000-0001-700b-8001-000000000007'::uuid, 'Parameter @permission', 'permission', 11, 'DbType.Int32', 6),
    ('01960000-0001-700b-8001-000000000008'::uuid, 'Parameter @email', 'email', 16, 'DbType.String', 7),
    ('01960000-0001-700b-8001-000000000009'::uuid, 'Parameter @status', 'status', 11, 'DbType.Int32', 8),
    ('01960000-0001-700b-8001-00000000000a'::uuid, 'Parameter @created_at', 'created_at', 27, 'DbType.DateTimeOffset', 9),
    ('01960000-0001-700b-8001-00000000000b'::uuid, 'Parameter @updated_at', 'updated_at', 27, 'DbType.DateTimeOffset', 10)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_insert' AND t.db_type = 11;

-- 2. account_get_by_id (db_type=11, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0002-700b-8000-000000000000'::uuid,
    'account_get_by_id',
    'Get account by primary id',
    NULL,
    $sql$MATCH (a:Account {id: $id})
RETURN a.id AS id, a.username AS username, a.password AS password, a.full_name AS full_name, a.phone_number AS phone_number,
       a.avatar_url AS avatar_url, a.permission AS permission, a.email AS email, a.status AS status, a.created_at AS created_at, a.updated_at AS updated_at$sql$,
    1,
    'AccountService.AuthenService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_id' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0002-700b-8001-000000000001'::uuid, 'Parameter @id', 'id', 9, 'DbType.Guid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_id' AND t.db_type = 11;

-- 3. account_get_by_ids (db_type=11, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0003-700b-8000-000000000000'::uuid,
    'account_get_by_ids',
    'Get accounts by list of ids',
    NULL,
    $sql$MATCH (a:Account)
WHERE a.id IN $ids
RETURN a.id AS id, a.username AS username, a.password AS password, a.full_name AS full_name, a.phone_number AS phone_number,
       a.avatar_url AS avatar_url, a.permission AS permission, a.email AS email, a.status AS status, a.created_at AS created_at, a.updated_at AS updated_at$sql$,
    1,
    'AccountService.AuthenService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_ids' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0003-700b-8001-000000000001'::uuid, 'Parameter @ids', 'ids', 13, 'DbType.Object', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_ids' AND t.db_type = 11;

-- 4. account_get_by_username_or_phone_number_or_email (db_type=11, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0004-700b-8000-000000000000'::uuid,
    'account_get_by_username_or_phone_number_or_email',
    'Get accounts matching username, phone_number, or email',
    NULL,
    $sql$MATCH (a:Account)
WHERE toLower(a.username) = toLower($username) OR toLower(a.phone_number) = toLower($phone_number) OR toLower(a.email) = toLower($email)
RETURN a.id AS id, a.username AS username, a.password AS password, a.full_name AS full_name, a.phone_number AS phone_number,
       a.avatar_url AS avatar_url, a.permission AS permission, a.email AS email, a.status AS status, a.created_at AS created_at, a.updated_at AS updated_at$sql$,
    1,
    'AccountService.AuthenService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_username_or_phone_number_or_email' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0004-700b-8001-000000000001'::uuid, 'Parameter @username', 'username', 16, 'DbType.String', 0),
    ('01960000-0004-700b-8001-000000000002'::uuid, 'Parameter @phone_number', 'phone_number', 16, 'DbType.String', 1),
    ('01960000-0004-700b-8001-000000000003'::uuid, 'Parameter @email', 'email', 16, 'DbType.String', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_username_or_phone_number_or_email' AND t.db_type = 11;

-- 5. account_get_by_username_and_password (db_type=11, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0005-700b-8000-000000000000'::uuid,
    'account_get_by_username_and_password',
    'Authenticate account by username/phone and password',
    NULL,
    $sql$MATCH (a:Account)
WHERE (toLower(a.username) = toLower($username) OR a.phone_number = $username) AND a.password = $password
RETURN a.id AS id, a.username AS username, a.password AS password, a.full_name AS full_name, a.phone_number AS phone_number,
       a.avatar_url AS avatar_url, a.permission AS permission, a.email AS email, a.status AS status, a.created_at AS created_at, a.updated_at AS updated_at$sql$,
    1,
    'AccountService.AuthenService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_username_and_password' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0005-700b-8001-000000000001'::uuid, 'Parameter @username', 'username', 16, 'DbType.String', 0),
    ('01960000-0005-700b-8001-000000000002'::uuid, 'Parameter @password', 'password', 16, 'DbType.String', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_username_and_password' AND t.db_type = 11;

-- 6. account_update_status (db_type=11, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0006-700b-8000-000000000000'::uuid,
    'account_update_status',
    'Update account status',
    NULL,
    $sql$MATCH (a:Account {id: $id}) SET a.status = $status, a.updated_at = coalesce($updated_at, datetime()) RETURN a.id AS id$sql$,
    1,
    'AccountService.AccountService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_update_status' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0006-700b-8001-000000000001'::uuid, 'Parameter @id', 'id', 9, 'DbType.Guid', 0),
    ('01960000-0006-700b-8001-000000000002'::uuid, 'Parameter @status', 'status', 11, 'DbType.Int32', 1),
    ('01960000-0006-700b-8001-000000000003'::uuid, 'Parameter @updated_at', 'updated_at', 27, 'DbType.DateTimeOffset', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_update_status' AND t.db_type = 11;

-- 7. account_update_password (db_type=11, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0007-700b-8000-000000000000'::uuid,
    'account_update_password',
    'Update account password',
    NULL,
    $sql$MATCH (a:Account {id: $id}) SET a.password = $password, a.updated_at = coalesce($updated_at, datetime()) RETURN a.id AS id$sql$,
    1,
    'AccountService.AccountService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_update_password' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0007-700b-8001-000000000001'::uuid, 'Parameter @id', 'id', 9, 'DbType.Guid', 0),
    ('01960000-0007-700b-8001-000000000002'::uuid, 'Parameter @password', 'password', 16, 'DbType.String', 1),
    ('01960000-0007-700b-8001-000000000003'::uuid, 'Parameter @updated_at', 'updated_at', 27, 'DbType.DateTimeOffset', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_update_password' AND t.db_type = 11;

-- 8. account_search (db_type=11, access_mode=1)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0008-700b-8000-000000000000'::uuid,
    'account_search',
    'Search active accounts with keyword, permissions, and paging',
    NULL,
    $sql$MATCH (a:Account)
WHERE a.status <> 0 AND ($keyword IS NULL OR toLower(a.username) CONTAINS toLower($keyword) OR toLower(a.full_name) CONTAINS toLower($keyword))
WITH collect(a) AS allRows, count(a) AS total_row
UNWIND allRows AS a
RETURN a.id AS id, a.username AS username, a.password AS password, a.full_name AS full_name, a.phone_number AS phone_number,
       a.avatar_url AS avatar_url, a.permission AS permission, a.email AS email, a.status AS status, a.created_at AS created_at, a.updated_at AS updated_at, total_row
ORDER BY a.created_at SKIP ($page_index * $page_size) LIMIT $page_size$sql$,
    1,
    'AccountService.AccountService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_search' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0008-700b-8001-000000000001'::uuid, 'Parameter @keyword', 'keyword', 16, 'DbType.String', 0),
    ('01960000-0008-700b-8001-000000000002'::uuid, 'Parameter @permissions', 'permissions', 13, 'DbType.Object', 1),
    ('01960000-0008-700b-8001-000000000003'::uuid, 'Parameter @page_size', 'page_size', 11, 'DbType.Int32', 2),
    ('01960000-0008-700b-8001-000000000004'::uuid, 'Parameter @page_index', 'page_index', 11, 'DbType.Int32', 3)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_search' AND t.db_type = 11;

-- 9. account_info_upsert (db_type=11, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0009-700b-8000-000000000000'::uuid,
    'account_info_upsert',
    'Upsert account profile info',
    NULL,
    $sql$MERGE (ai:AccountInfo {id: $id})
SET ai.acc_srv_account_id = $acc_srv_account_id, ai.full_name = $full_name, ai.date_of_birth = $date_of_birth,
    ai.gender = $gender, ai.occupation = $occupation, ai.marital_status = $marital_status, ai.bio = $bio,
    ai.website = $website, ai.social_links = $social_links, ai.identification_number = $identification_number,
    ai.passport_number = $passport_number, ai.tax_code = $tax_code, ai.company_name = $company_name,
    ai.company_address = $company_address, ai.status = $status, ai.current_lang_code = $current_lang_code,
    ai.created_at = coalesce($created_at, datetime()), ai.updated_at = coalesce($updated_at, datetime())
RETURN ai.id AS id$sql$,
    1,
    'AccountService.AccountInfoService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_upsert' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0009-700b-8001-000000000001'::uuid, 'Parameter @id', 'id', 9, 'DbType.Guid', 0),
    ('01960000-0009-700b-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 9, 'DbType.Guid', 1),
    ('01960000-0009-700b-8001-000000000003'::uuid, 'Parameter @full_name', 'full_name', 16, 'DbType.String', 2),
    ('01960000-0009-700b-8001-000000000004'::uuid, 'Parameter @date_of_birth', 'date_of_birth', 5, 'DbType.Date', 3),
    ('01960000-0009-700b-8001-000000000005'::uuid, 'Parameter @gender', 'gender', 11, 'DbType.Int32', 4),
    ('01960000-0009-700b-8001-000000000006'::uuid, 'Parameter @occupation', 'occupation', 16, 'DbType.String', 5),
    ('01960000-0009-700b-8001-000000000007'::uuid, 'Parameter @marital_status', 'marital_status', 16, 'DbType.String', 6),
    ('01960000-0009-700b-8001-000000000008'::uuid, 'Parameter @bio', 'bio', 16, 'DbType.String', 7),
    ('01960000-0009-700b-8001-000000000009'::uuid, 'Parameter @website', 'website', 16, 'DbType.String', 8),
    ('01960000-0009-700b-8001-00000000000a'::uuid, 'Parameter @social_links', 'social_links', 16, 'DbType.String', 9),
    ('01960000-0009-700b-8001-00000000000b'::uuid, 'Parameter @identification_number', 'identification_number', 16, 'DbType.String', 10),
    ('01960000-0009-700b-8001-00000000000c'::uuid, 'Parameter @passport_number', 'passport_number', 16, 'DbType.String', 11),
    ('01960000-0009-700b-8001-00000000000d'::uuid, 'Parameter @tax_code', 'tax_code', 16, 'DbType.String', 12),
    ('01960000-0009-700b-8001-00000000000e'::uuid, 'Parameter @company_name', 'company_name', 16, 'DbType.String', 13),
    ('01960000-0009-700b-8001-00000000000f'::uuid, 'Parameter @company_address', 'company_address', 16, 'DbType.String', 14),
    ('01960000-0009-700b-8001-000000000010'::uuid, 'Parameter @status', 'status', 11, 'DbType.Int32', 15),
    ('01960000-0009-700b-8001-000000000011'::uuid, 'Parameter @current_lang_code', 'current_lang_code', 16, 'DbType.String', 16),
    ('01960000-0009-700b-8001-000000000012'::uuid, 'Parameter @created_at', 'created_at', 27, 'DbType.DateTimeOffset', 17),
    ('01960000-0009-700b-8001-000000000013'::uuid, 'Parameter @updated_at', 'updated_at', 27, 'DbType.DateTimeOffset', 18)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_upsert' AND t.db_type = 11;

-- 10. account_info_active_get_by_id (db_type=11, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000a-700b-8000-000000000000'::uuid,
    'account_info_active_get_by_id',
    'Get active account info by account id',
    NULL,
    $sql$MATCH (ai:AccountInfo {acc_srv_account_id: $account_id, status: 1})
RETURN ai.id AS id, ai.acc_srv_account_id AS acc_srv_account_id, ai.full_name AS full_name, ai.date_of_birth AS date_of_birth,
       ai.gender AS gender, ai.occupation AS occupation, ai.marital_status AS marital_status, ai.bio AS bio, ai.website AS website,
       ai.social_links AS social_links, ai.identification_number AS identification_number, ai.passport_number AS passport_number,
       ai.tax_code AS tax_code, ai.company_name AS company_name, ai.company_address AS company_address,
       ai.status AS status, ai.current_lang_code AS current_lang_code, ai.created_at AS created_at, ai.updated_at AS updated_at$sql$,
    1,
    'AccountService.AuthenService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_active_get_by_id' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000a-700b-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 9, 'DbType.Guid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_active_get_by_id' AND t.db_type = 11;

-- 11. account_info_active_get_by_ids (db_type=11, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000b-700b-8000-000000000000'::uuid,
    'account_info_active_get_by_ids',
    'Get active account info by account ids',
    NULL,
    $sql$MATCH (ai:AccountInfo)
WHERE ai.acc_srv_account_id IN $account_ids AND ai.status = 1
RETURN ai.id AS id, ai.acc_srv_account_id AS acc_srv_account_id, ai.full_name AS full_name, ai.date_of_birth AS date_of_birth,
       ai.gender AS gender, ai.occupation AS occupation, ai.marital_status AS marital_status, ai.bio AS bio, ai.website AS website,
       ai.social_links AS social_links, ai.identification_number AS identification_number, ai.passport_number AS passport_number,
       ai.tax_code AS tax_code, ai.company_name AS company_name, ai.company_address AS company_address,
       ai.status AS status, ai.current_lang_code AS current_lang_code, ai.created_at AS created_at, ai.updated_at AS updated_at$sql$,
    1,
    'HCare.AccountService.AuthenticationService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_active_get_by_ids' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000b-700b-8001-000000000001'::uuid, 'Parameter @account_ids', 'account_ids', 13, 'DbType.Object', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_active_get_by_ids' AND t.db_type = 11;

-- 12. account_address_upsert (db_type=11, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000c-700b-8000-000000000000'::uuid,
    'account_address_upsert',
    'Upsert account address',
    NULL,
    $sql$MERGE (ad:AccountAddress {id: $id})
SET ad.acc_srv_account_id = $acc_srv_account_id, ad.country_id = $country_id, ad.province_id = $province_id,
    ad.district_id = $district_id, ad.ward_id = $ward_id, ad.address_line = $address_line, ad.address_type = $address_type,
    ad.province_code = $province_code, ad.created_at = coalesce($created_at, datetime()), ad.updated_at = coalesce($updated_at, datetime())
RETURN ad.id AS id$sql$,
    1,
    'AccountService.AccountInfoService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_address_upsert' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000c-700b-8001-000000000001'::uuid, 'Parameter @id', 'id', 9, 'DbType.Guid', 0),
    ('01960000-000c-700b-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 9, 'DbType.Guid', 1),
    ('01960000-000c-700b-8001-000000000003'::uuid, 'Parameter @country_id', 'country_id', 9, 'DbType.Guid', 2),
    ('01960000-000c-700b-8001-000000000004'::uuid, 'Parameter @province_id', 'province_id', 9, 'DbType.Guid', 3),
    ('01960000-000c-700b-8001-000000000005'::uuid, 'Parameter @district_id', 'district_id', 9, 'DbType.Guid', 4),
    ('01960000-000c-700b-8001-000000000006'::uuid, 'Parameter @ward_id', 'ward_id', 9, 'DbType.Guid', 5),
    ('01960000-000c-700b-8001-000000000007'::uuid, 'Parameter @address_line', 'address_line', 16, 'DbType.String', 6),
    ('01960000-000c-700b-8001-000000000008'::uuid, 'Parameter @address_type', 'address_type', 11, 'DbType.Int32', 7),
    ('01960000-000c-700b-8001-000000000009'::uuid, 'Parameter @province_code', 'province_code', 16, 'DbType.String', 8),
    ('01960000-000c-700b-8001-00000000000a'::uuid, 'Parameter @created_at', 'created_at', 27, 'DbType.DateTimeOffset', 9),
    ('01960000-000c-700b-8001-00000000000b'::uuid, 'Parameter @updated_at', 'updated_at', 27, 'DbType.DateTimeOffset', 10)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_address_upsert' AND t.db_type = 11;

-- 13. account_addresses_get_by_ids (db_type=11, access_mode=1)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000d-700b-8000-000000000000'::uuid,
    'account_addresses_get_by_ids',
    'Get account addresses by address ids',
    NULL,
    $sql$MATCH (ad:AccountAddress)
WHERE ad.id IN $ids
RETURN ad.id AS id, ad.acc_srv_account_id AS acc_srv_account_id, ad.country_id AS country_id, ad.province_id AS province_id,
       ad.district_id AS district_id, ad.ward_id AS ward_id, ad.address_line AS address_line, ad.address_type AS address_type,
       ad.province_code AS province_code, ad.created_at AS created_at, ad.updated_at AS updated_at$sql$,
    1,
    'HCare.AccountService.AccountInfoService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_addresses_get_by_ids' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000d-700b-8001-000000000001'::uuid, 'Parameter @ids', 'ids', 13, 'DbType.Object', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_addresses_get_by_ids' AND t.db_type = 11;

-- 14. account_addresses_default_get_by_account_ids (db_type=11, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000e-700b-8000-000000000000'::uuid,
    'account_addresses_default_get_by_account_ids',
    'Get default addresses by account ids',
    NULL,
    $sql$MATCH (ad:AccountAddress)
WHERE ad.acc_srv_account_id IN $account_ids AND ad.address_type = 1
RETURN ad.id AS id, ad.acc_srv_account_id AS acc_srv_account_id, ad.country_id AS country_id, ad.province_id AS province_id,
       ad.district_id AS district_id, ad.ward_id AS ward_id, ad.address_line AS address_line, ad.address_type AS address_type,
       ad.province_code AS province_code, ad.created_at AS created_at, ad.updated_at AS updated_at$sql$,
    1,
    'HCare.AccountService.AuthenticationService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_addresses_default_get_by_account_ids' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000e-700b-8001-000000000001'::uuid, 'Parameter @account_ids', 'account_ids', 13, 'DbType.Object', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_addresses_default_get_by_account_ids' AND t.db_type = 11;

-- 15. account_login_upsert (db_type=11, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000f-700b-8000-000000000000'::uuid,
    'account_login_upsert',
    'Upsert active login session',
    NULL,
    $sql$MERGE (l:AccountLogin {id: $id})
SET l.acc_srv_account_id = $acc_srv_account_id, l.username = $username, l.password = $password, l.auth_type = $auth_type,
    l.login_type = $login_type, l.full_name = $full_name, l.phone_number = $phone_number, l.device_id = $device_id,
    l.token = $token, l.refresh_token = $refresh_token, l.permission = $permission, l.session_id = $session_id,
    l.minute_expire = $minute_expire, l.token_status = $token_status, l.avatar_url = $avatar_url, l.email = $email,
    l.refresh_token_date = $refresh_token_date, l.last_sync_date = coalesce($last_sync_date, datetime()),
    l.created_at = coalesce($created_at, datetime()), l.updated_at = coalesce($updated_at, datetime())
RETURN l.id AS id$sql$,
    1,
    'AccountService.AuthenService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_upsert' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000f-700b-8001-000000000001'::uuid, 'Parameter @id', 'id', 9, 'DbType.Guid', 0),
    ('01960000-000f-700b-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 9, 'DbType.Guid', 1),
    ('01960000-000f-700b-8001-000000000003'::uuid, 'Parameter @username', 'username', 16, 'DbType.String', 2),
    ('01960000-000f-700b-8001-000000000004'::uuid, 'Parameter @password', 'password', 16, 'DbType.String', 3),
    ('01960000-000f-700b-8001-000000000005'::uuid, 'Parameter @auth_type', 'auth_type', 11, 'DbType.Int32', 4),
    ('01960000-000f-700b-8001-000000000006'::uuid, 'Parameter @login_type', 'login_type', 11, 'DbType.Int32', 5),
    ('01960000-000f-700b-8001-000000000007'::uuid, 'Parameter @full_name', 'full_name', 16, 'DbType.String', 6),
    ('01960000-000f-700b-8001-000000000008'::uuid, 'Parameter @phone_number', 'phone_number', 16, 'DbType.String', 7),
    ('01960000-000f-700b-8001-000000000009'::uuid, 'Parameter @device_id', 'device_id', 16, 'DbType.String', 8),
    ('01960000-000f-700b-8001-00000000000a'::uuid, 'Parameter @token', 'token', 16, 'DbType.String', 9),
    ('01960000-000f-700b-8001-00000000000b'::uuid, 'Parameter @refresh_token', 'refresh_token', 16, 'DbType.String', 10),
    ('01960000-000f-700b-8001-00000000000c'::uuid, 'Parameter @permission', 'permission', 11, 'DbType.Int32', 11),
    ('01960000-000f-700b-8001-00000000000d'::uuid, 'Parameter @session_id', 'session_id', 16, 'DbType.String', 12),
    ('01960000-000f-700b-8001-00000000000e'::uuid, 'Parameter @minute_expire', 'minute_expire', 11, 'DbType.Int32', 13),
    ('01960000-000f-700b-8001-00000000000f'::uuid, 'Parameter @token_status', 'token_status', 11, 'DbType.Int32', 14),
    ('01960000-000f-700b-8001-000000000010'::uuid, 'Parameter @avatar_url', 'avatar_url', 16, 'DbType.String', 15),
    ('01960000-000f-700b-8001-000000000011'::uuid, 'Parameter @email', 'email', 16, 'DbType.String', 16),
    ('01960000-000f-700b-8001-000000000012'::uuid, 'Parameter @refresh_token_date', 'refresh_token_date', 27, 'DbType.DateTimeOffset', 17),
    ('01960000-000f-700b-8001-000000000013'::uuid, 'Parameter @last_sync_date', 'last_sync_date', 27, 'DbType.DateTimeOffset', 18),
    ('01960000-000f-700b-8001-000000000014'::uuid, 'Parameter @created_at', 'created_at', 27, 'DbType.DateTimeOffset', 19),
    ('01960000-000f-700b-8001-000000000015'::uuid, 'Parameter @updated_at', 'updated_at', 27, 'DbType.DateTimeOffset', 20)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_upsert' AND t.db_type = 11;

-- 16. account_login_info_get_by_session_id (db_type=11, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0010-700b-8000-000000000000'::uuid,
    'account_login_info_get_by_session_id',
    'Get login session by session_id',
    NULL,
    $sql$MATCH (l:AccountLogin {session_id: $session_id})
RETURN l.id AS id, l.acc_srv_account_id AS acc_srv_account_id, l.username AS username, l.password AS password,
       l.auth_type AS auth_type, l.login_type AS login_type, l.full_name AS full_name, l.phone_number AS phone_number,
       l.device_id AS device_id, l.token AS token, l.refresh_token AS refresh_token, l.permission AS permission,
       l.session_id AS session_id, l.minute_expire AS minute_expire, l.token_status AS token_status,
       l.avatar_url AS avatar_url, l.email AS email, l.refresh_token_date AS refresh_token_date,
       l.last_sync_date AS last_sync_date, l.created_at AS created_at, l.updated_at AS updated_at$sql$,
    1,
    'AccountService.AuthenService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_get_by_session_id' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0010-700b-8001-000000000001'::uuid, 'Parameter @session_id', 'session_id', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_info_get_by_session_id' AND t.db_type = 11;

-- 17. account_login_info_get_by_refresh_token (db_type=11, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0011-700b-8000-000000000000'::uuid,
    'account_login_info_get_by_refresh_token',
    'Get login session by refresh_token',
    NULL,
    $sql$MATCH (l:AccountLogin {refresh_token: $refresh_token})
RETURN l.id AS id, l.acc_srv_account_id AS acc_srv_account_id, l.username AS username, l.password AS password,
       l.auth_type AS auth_type, l.login_type AS login_type, l.full_name AS full_name, l.phone_number AS phone_number,
       l.device_id AS device_id, l.token AS token, l.refresh_token AS refresh_token, l.permission AS permission,
       l.session_id AS session_id, l.minute_expire AS minute_expire, l.token_status AS token_status,
       l.avatar_url AS avatar_url, l.email AS email, l.refresh_token_date AS refresh_token_date,
       l.last_sync_date AS last_sync_date, l.created_at AS created_at, l.updated_at AS updated_at$sql$,
    1,
    'AccountService.AuthenService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_get_by_refresh_token' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0011-700b-8001-000000000001'::uuid, 'Parameter @refresh_token', 'refresh_token', 16, 'DbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_info_get_by_refresh_token' AND t.db_type = 11;

-- 18. account_login_logout_by_session_id (db_type=11, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0012-700b-8000-000000000000'::uuid,
    'account_login_logout_by_session_id',
    'Invalidate login session by session_id',
    NULL,
    $sql$MATCH (l:AccountLogin {session_id: $session_id}) SET l.token_status = 0, l.updated_at = coalesce($updated_at, datetime()) RETURN l.id AS id$sql$,
    1,
    'AccountService.AuthenService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_logout_by_session_id' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0012-700b-8001-000000000001'::uuid, 'Parameter @session_id', 'session_id', 16, 'DbType.String', 0),
    ('01960000-0012-700b-8001-000000000002'::uuid, 'Parameter @updated_at', 'updated_at', 27, 'DbType.DateTimeOffset', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_logout_by_session_id' AND t.db_type = 11;

-- 19. account_login_hist_insert (db_type=11, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0013-700b-8000-000000000000'::uuid,
    'account_login_hist_insert',
    'Insert login history record',
    NULL,
    $sql$MERGE (h:AccountLoginHist {id: $id})
SET h.acc_srv_account_id = $acc_srv_account_id, h.username = $username, h.password = $password, h.auth_type = $auth_type,
    h.login_type = $login_type, h.full_name = $full_name, h.phone_number = $phone_number, h.device_id = $device_id,
    h.token = $token, h.refresh_token = $refresh_token, h.permission = $permission, h.session_id = $session_id,
    h.minute_expire = $minute_expire, h.token_status = $token_status, h.avatar_url = $avatar_url, h.email = $email,
    h.refresh_token_date = $refresh_token_date, h.last_sync_date = coalesce($last_sync_date, datetime()),
    h.created_at = coalesce($created_at, datetime()), h.updated_at = coalesce($updated_at, datetime())
RETURN h.id AS id$sql$,
    1,
    'AccountService.AuthenService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_hist_insert' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0013-700b-8001-000000000001'::uuid, 'Parameter @id', 'id', 9, 'DbType.Guid', 0),
    ('01960000-0013-700b-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 9, 'DbType.Guid', 1),
    ('01960000-0013-700b-8001-000000000003'::uuid, 'Parameter @username', 'username', 16, 'DbType.String', 2),
    ('01960000-0013-700b-8001-000000000004'::uuid, 'Parameter @password', 'password', 16, 'DbType.String', 3),
    ('01960000-0013-700b-8001-000000000005'::uuid, 'Parameter @auth_type', 'auth_type', 11, 'DbType.Int32', 4),
    ('01960000-0013-700b-8001-000000000006'::uuid, 'Parameter @login_type', 'login_type', 11, 'DbType.Int32', 5),
    ('01960000-0013-700b-8001-000000000007'::uuid, 'Parameter @full_name', 'full_name', 16, 'DbType.String', 6),
    ('01960000-0013-700b-8001-000000000008'::uuid, 'Parameter @phone_number', 'phone_number', 16, 'DbType.String', 7),
    ('01960000-0013-700b-8001-000000000009'::uuid, 'Parameter @device_id', 'device_id', 16, 'DbType.String', 8),
    ('01960000-0013-700b-8001-00000000000a'::uuid, 'Parameter @token', 'token', 16, 'DbType.String', 9),
    ('01960000-0013-700b-8001-00000000000b'::uuid, 'Parameter @refresh_token', 'refresh_token', 16, 'DbType.String', 10),
    ('01960000-0013-700b-8001-00000000000c'::uuid, 'Parameter @permission', 'permission', 11, 'DbType.Int32', 11),
    ('01960000-0013-700b-8001-00000000000d'::uuid, 'Parameter @session_id', 'session_id', 16, 'DbType.String', 12),
    ('01960000-0013-700b-8001-00000000000e'::uuid, 'Parameter @minute_expire', 'minute_expire', 11, 'DbType.Int32', 13),
    ('01960000-0013-700b-8001-00000000000f'::uuid, 'Parameter @token_status', 'token_status', 11, 'DbType.Int32', 14),
    ('01960000-0013-700b-8001-000000000010'::uuid, 'Parameter @avatar_url', 'avatar_url', 16, 'DbType.String', 15),
    ('01960000-0013-700b-8001-000000000011'::uuid, 'Parameter @email', 'email', 16, 'DbType.String', 16),
    ('01960000-0013-700b-8001-000000000012'::uuid, 'Parameter @refresh_token_date', 'refresh_token_date', 27, 'DbType.DateTimeOffset', 17),
    ('01960000-0013-700b-8001-000000000013'::uuid, 'Parameter @last_sync_date', 'last_sync_date', 27, 'DbType.DateTimeOffset', 18),
    ('01960000-0013-700b-8001-000000000014'::uuid, 'Parameter @created_at', 'created_at', 27, 'DbType.DateTimeOffset', 19),
    ('01960000-0013-700b-8001-000000000015'::uuid, 'Parameter @updated_at', 'updated_at', 27, 'DbType.DateTimeOffset', 20)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_hist_insert' AND t.db_type = 11;

-- 20. account_group_upsert (db_type=11, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0014-700b-8000-000000000000'::uuid,
    'account_group_upsert',
    'Upsert account group membership',
    NULL,
    $sql$MERGE (g:AccountGroup {id: $id, acc_srv_account_leader_id: $acc_srv_account_leader_id, acc_srv_account_member: $acc_srv_account_member})
SET g.group_name = $group_name, g.group_type = $group_type,
    g.created_at = coalesce($created_at, datetime()), g.updated_at = coalesce($updated_at, datetime())
RETURN g.id AS id$sql$,
    1,
    'AccountService.AccountGroupService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_upsert' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0014-700b-8001-000000000001'::uuid, 'Parameter @id', 'id', 9, 'DbType.Guid', 0),
    ('01960000-0014-700b-8001-000000000002'::uuid, 'Parameter @acc_srv_account_leader_id', 'acc_srv_account_leader_id', 9, 'DbType.Guid', 1),
    ('01960000-0014-700b-8001-000000000003'::uuid, 'Parameter @acc_srv_account_member', 'acc_srv_account_member', 9, 'DbType.Guid', 2),
    ('01960000-0014-700b-8001-000000000004'::uuid, 'Parameter @group_name', 'group_name', 16, 'DbType.String', 3),
    ('01960000-0014-700b-8001-000000000005'::uuid, 'Parameter @group_type', 'group_type', 11, 'DbType.Int32', 4),
    ('01960000-0014-700b-8001-000000000006'::uuid, 'Parameter @created_at', 'created_at', 27, 'DbType.DateTimeOffset', 5),
    ('01960000-0014-700b-8001-000000000007'::uuid, 'Parameter @updated_at', 'updated_at', 27, 'DbType.DateTimeOffset', 6)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_upsert' AND t.db_type = 11;

-- 21. account_group_get_by_group_ids (db_type=11, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0015-700b-8000-000000000000'::uuid,
    'account_group_get_by_group_ids',
    'Get account groups by group_ids with paging',
    NULL,
    $sql$MATCH (g:AccountGroup)
WHERE g.id IN $group_ids
RETURN g.id AS id, g.acc_srv_account_leader_id AS acc_srv_account_leader_id, g.acc_srv_account_member AS acc_srv_account_member,
       g.group_name AS group_name, g.group_type AS group_type, g.created_at AS created_at, g.updated_at AS updated_at
ORDER BY g.id, g.created_at SKIP ($page_index * $page_size) LIMIT $page_size$sql$,
    1,
    'AccountService.AccountGroupService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_get_by_group_ids' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0015-700b-8001-000000000001'::uuid, 'Parameter @group_ids', 'group_ids', 13, 'DbType.Object', 0),
    ('01960000-0015-700b-8001-000000000002'::uuid, 'Parameter @page_size', 'page_size', 11, 'DbType.Int32', 1),
    ('01960000-0015-700b-8001-000000000003'::uuid, 'Parameter @page_index', 'page_index', 11, 'DbType.Int32', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_get_by_group_ids' AND t.db_type = 11;

-- 22. account_group_delete_member (db_type=11, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0016-700b-8000-000000000000'::uuid,
    'account_group_delete_member',
    'Delete account group member or group entry',
    NULL,
    $sql$MATCH (g:AccountGroup {id: $id, acc_srv_account_leader_id: $acc_srv_account_leader_id, acc_srv_account_member: $acc_srv_account_member}) DETACH DELETE g$sql$,
    1,
    'AccountService.AccountGroupService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_delete_member' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0016-700b-8001-000000000001'::uuid, 'Parameter @id', 'id', 9, 'DbType.Guid', 0),
    ('01960000-0016-700b-8001-000000000002'::uuid, 'Parameter @acc_srv_account_leader_id', 'acc_srv_account_leader_id', 9, 'DbType.Guid', 1),
    ('01960000-0016-700b-8001-000000000003'::uuid, 'Parameter @acc_srv_account_member', 'acc_srv_account_member', 9, 'DbType.Guid', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_delete_member' AND t.db_type = 11;

-- 23. account_permission_controller_upsert (db_type=11, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0017-700b-8000-000000000000'::uuid,
    'account_permission_controller_upsert',
    'Upsert permission controller metadata',
    NULL,
    $sql$MERGE (c:AccountPermissionController {host_code: $host_code, code: $code})
SET c.version_id = $version_id, c.permission = $permission, c.description = $description,
    c.required_permission = $required_permission, c.created_at = coalesce($created_at, datetime()), c.updated_at = coalesce($updated_at, datetime())
RETURN c.code AS code$sql$,
    1,
    'AccountService.AccountPermissionService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_controller_upsert' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0017-700b-8001-000000000001'::uuid, 'Parameter @host_code', 'host_code', 16, 'DbType.String', 0),
    ('01960000-0017-700b-8001-000000000002'::uuid, 'Parameter @version_id', 'version_id', 9, 'DbType.Guid', 1),
    ('01960000-0017-700b-8001-000000000003'::uuid, 'Parameter @code', 'code', 16, 'DbType.String', 2),
    ('01960000-0017-700b-8001-000000000004'::uuid, 'Parameter @permission', 'permission', 11, 'DbType.Int32', 3),
    ('01960000-0017-700b-8001-000000000005'::uuid, 'Parameter @description', 'description', 16, 'DbType.String', 4),
    ('01960000-0017-700b-8001-000000000006'::uuid, 'Parameter @required_permission', 'required_permission', 11, 'DbType.Int32', 5),
    ('01960000-0017-700b-8001-000000000007'::uuid, 'Parameter @created_at', 'created_at', 27, 'DbType.DateTimeOffset', 6),
    ('01960000-0017-700b-8001-000000000008'::uuid, 'Parameter @updated_at', 'updated_at', 27, 'DbType.DateTimeOffset', 7)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_controller_upsert' AND t.db_type = 11;

-- 24. account_permission_controller_get_by_codes (db_type=11, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0018-700b-8000-000000000000'::uuid,
    'account_permission_controller_get_by_codes',
    'Get permission controllers by codes',
    NULL,
    $sql$MATCH (c:AccountPermissionController)
WHERE c.code IN $codes
RETURN c.host_code AS host_code, c.version_id AS version_id, c.code AS code, c.permission AS permission,
       c.description AS description, c.required_permission AS required_permission, c.created_at AS created_at, c.updated_at AS updated_at$sql$,
    1,
    'AccountService.AccountPermissionService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_controller_get_by_codes' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0018-700b-8001-000000000001'::uuid, 'Parameter @codes', 'codes', 13, 'DbType.Object', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_controller_get_by_codes' AND t.db_type = 11;

-- 25. account_exception_controller_delete_old_version_by_host_code (db_type=11, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0019-700b-8000-000000000000'::uuid,
    'account_exception_controller_delete_old_version_by_host_code',
    'Delete outdated permission controllers for host_code',
    NULL,
    $sql$MATCH (c:AccountPermissionController {host_code: $host_code}) WHERE c.version_id <> $version_id DETACH DELETE c$sql$,
    1,
    'AccountService.AccountPermissionService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_delete_old_version_by_host_code' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0019-700b-8001-000000000001'::uuid, 'Parameter @host_code', 'host_code', 16, 'DbType.String', 0),
    ('01960000-0019-700b-8001-000000000002'::uuid, 'Parameter @version_id', 'version_id', 9, 'DbType.Guid', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_delete_old_version_by_host_code' AND t.db_type = 11;

-- 26. account_permission_exception_upsert (db_type=11, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001a-700b-8000-000000000000'::uuid,
    'account_permission_exception_upsert',
    'Upsert account permission exception',
    NULL,
    $sql$MERGE (e:AccountPermissionException {acc_srv_account_id: $acc_srv_account_id, acc_srv_account_permission_controller_code: $acc_srv_account_permission_controller_code})
SET e.access_permission = $access_permission, e.created_at = coalesce($created_at, datetime()), e.updated_at = coalesce($updated_at, datetime())
RETURN e.acc_srv_account_id AS acc_srv_account_id$sql$,
    1,
    'AccountService.AccountPermissionService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_upsert' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001a-700b-8001-000000000001'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 9, 'DbType.Guid', 0),
    ('01960000-001a-700b-8001-000000000002'::uuid, 'Parameter @acc_srv_account_permission_controller_code', 'acc_srv_account_permission_controller_code', 16, 'DbType.String', 1),
    ('01960000-001a-700b-8001-000000000003'::uuid, 'Parameter @access_permission', 'access_permission', 11, 'DbType.Int32', 2),
    ('01960000-001a-700b-8001-000000000004'::uuid, 'Parameter @created_at', 'created_at', 27, 'DbType.DateTimeOffset', 3),
    ('01960000-001a-700b-8001-000000000005'::uuid, 'Parameter @updated_at', 'updated_at', 27, 'DbType.DateTimeOffset', 4)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_exception_upsert' AND t.db_type = 11;

-- 27. account_exception_controller_get_by_account_id (db_type=11, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001b-700b-8000-000000000000'::uuid,
    'account_exception_controller_get_by_account_id',
    'Get permission exceptions by account_id',
    NULL,
    $sql$MATCH (e:AccountPermissionException {acc_srv_account_id: $account_id})
RETURN e.acc_srv_account_id AS acc_srv_account_id, e.acc_srv_account_permission_controller_code AS acc_srv_account_permission_controller_code,
       e.access_permission AS access_permission, e.created_at AS created_at, e.updated_at AS updated_at$sql$,
    1,
    'AccountService.AccountPermissionService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_get_by_account_id' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001b-700b-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 9, 'DbType.Guid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_get_by_account_id' AND t.db_type = 11;

-- 28. account_exception_controller_get_by_account_id_and_controller_codes (db_type=11, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001c-700b-8000-000000000000'::uuid,
    'account_exception_controller_get_by_account_id_and_controller_codes',
    'Get permission exceptions by account_id and controller_codes',
    NULL,
    $sql$MATCH (e:AccountPermissionException {acc_srv_account_id: $account_id})
WHERE e.acc_srv_account_permission_controller_code IN $controller_codes
RETURN e.acc_srv_account_id AS acc_srv_account_id, e.acc_srv_account_permission_controller_code AS acc_srv_account_permission_controller_code,
       e.access_permission AS access_permission, e.created_at AS created_at, e.updated_at AS updated_at$sql$,
    1,
    'AccountService.AccountPermissionService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_get_by_account_id_and_controller_codes' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001c-700b-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 9, 'DbType.Guid', 0),
    ('01960000-001c-700b-8001-000000000002'::uuid, 'Parameter @controller_codes', 'controller_codes', 13, 'DbType.Object', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_get_by_account_id_and_controller_codes' AND t.db_type = 11;

-- 29. account_group_permission_get_list_code_by_group_ids (db_type=11, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001d-700b-8000-000000000000'::uuid,
    'account_group_permission_get_list_code_by_group_ids',
    'Get distinct permission controller codes by group_ids',
    NULL,
    $sql$MATCH (gp:AccountGroupPermissionController)
WHERE gp.acc_srv_account_group_id IN $group_ids
WITH gp ORDER BY gp.created_at DESC
WITH gp.acc_srv_account_permission_controller_code AS code, head(collect(gp)) AS latest
RETURN latest.acc_srv_account_group_id AS acc_srv_account_group_id,
       latest.acc_srv_account_permission_controller_code AS acc_srv_account_permission_controller_code,
       latest.access_permission AS access_permission, latest.created_at AS created_at, latest.updated_at AS updated_at$sql$,
    1,
    'HCare.AccountService.PermissionControllerService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_permission_get_list_code_by_group_ids' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001d-700b-8001-000000000001'::uuid, 'Parameter @group_ids', 'group_ids', 13, 'DbType.Object', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_permission_get_list_code_by_group_ids' AND t.db_type = 11;

-- 30. account_login_info_to_hist (db_type=11, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001e-700b-8000-000000000000'::uuid,
    'account_login_info_to_hist',
    'Archive expired or logged-out login rows into login_hist',
    NULL,
    $sql$MATCH (l:AccountLogin)
WHERE l.token_status = 0
CREATE (h:AccountLoginHist)
SET h = properties(l)
DETACH DELETE l$sql$,
    1,
    'AccountService.AuthenService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_to_hist' AND db_type = 11);

-- 31. account_permission_exception_delete_orphaned (db_type=11, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001f-700b-8000-000000000000'::uuid,
    'account_permission_exception_delete_orphaned',
    'Delete orphaned permission exception rows',
    NULL,
    $sql$MATCH (e:AccountPermissionException)
WHERE NOT EXISTS { MATCH (c:AccountPermissionController {code: e.acc_srv_account_permission_controller_code}) }
DETACH DELETE e$sql$,
    1,
    'AccountService.AccountPermissionService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_delete_orphaned' AND db_type = 11);

-- 32. account_permission_exception_reconcile (db_type=11, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0020-700b-8000-000000000000'::uuid,
    'account_permission_exception_reconcile',
    'Reconcile redundant permission exceptions matching controller bitmask',
    NULL,
    $sql$MATCH (e:AccountPermissionException)
WHERE e.acc_srv_account_permission_controller_code IN $controller_codes
  AND (e.access_permission = $enable_access OR e.access_permission = $disable_access)
DETACH DELETE e$sql$,
    1,
    'AccountService.AccountPermissionService',
    11,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_reconcile' AND db_type = 11);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0020-700b-8001-000000000001'::uuid, 'Parameter @controller_codes', 'controller_codes', 13, 'DbType.Object', 0),
    ('01960000-0020-700b-8001-000000000002'::uuid, 'Parameter @enable_access', 'enable_access', 11, 'DbType.Int32', 1),
    ('01960000-0020-700b-8001-000000000003'::uuid, 'Parameter @disable_access', 'disable_access', 11, 'DbType.Int32', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_exception_reconcile' AND t.db_type = 11;

COMMIT;

