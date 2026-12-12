-- Seed all 32 Account operations for EDb.Postgres (3) and EDb.YugaBytePg (8)
BEGIN;

-- 1. account_insert (db_type=3, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0001-7003-8000-000000000000'::uuid,
    'account_insert',
    'Insert new account record',
    NULL,
    $sql$INSERT INTO public.acc_srv_account (id, username, password, full_name, phone_number, avatar_url, permission, email, status, created_at, updated_at)
VALUES (@id, @username, @password, @full_name, @phone_number, @avatar_url, @permission, @email, @status, COALESCE(@created_at, NOW()), COALESCE(@updated_at, NOW()))
ON CONFLICT (id) DO UPDATE SET
    username = EXCLUDED.username,
    password = EXCLUDED.password,
    full_name = EXCLUDED.full_name,
    phone_number = EXCLUDED.phone_number,
    avatar_url = EXCLUDED.avatar_url,
    permission = EXCLUDED.permission,
    email = EXCLUDED.email,
    status = EXCLUDED.status,
    updated_at = EXCLUDED.updated_at;$sql$,
    1,
    'AccountService.AuthenticationService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_insert' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0001-7003-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'NpgsqlDbType.Uuid', 0),
    ('01960000-0001-7003-8001-000000000002'::uuid, 'Parameter @username', 'username', 22, 'NpgsqlDbType.Varchar', 1),
    ('01960000-0001-7003-8001-000000000003'::uuid, 'Parameter @password', 'password', 22, 'NpgsqlDbType.Varchar', 2),
    ('01960000-0001-7003-8001-000000000004'::uuid, 'Parameter @full_name', 'full_name', 22, 'NpgsqlDbType.Varchar', 3),
    ('01960000-0001-7003-8001-000000000005'::uuid, 'Parameter @phone_number', 'phone_number', 22, 'NpgsqlDbType.Varchar', 4),
    ('01960000-0001-7003-8001-000000000006'::uuid, 'Parameter @avatar_url', 'avatar_url', 22, 'NpgsqlDbType.Varchar', 5),
    ('01960000-0001-7003-8001-000000000007'::uuid, 'Parameter @permission', 'permission', 9, 'NpgsqlDbType.Integer', 6),
    ('01960000-0001-7003-8001-000000000008'::uuid, 'Parameter @email', 'email', 22, 'NpgsqlDbType.Varchar', 7),
    ('01960000-0001-7003-8001-000000000009'::uuid, 'Parameter @status', 'status', 9, 'NpgsqlDbType.Integer', 8),
    ('01960000-0001-7003-8001-00000000000a'::uuid, 'Parameter @created_at', 'created_at', 26, 'NpgsqlDbType.TimestampTz', 9),
    ('01960000-0001-7003-8001-00000000000b'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'NpgsqlDbType.TimestampTz', 10)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_insert' AND t.db_type = 3;

-- 2. account_get_by_id (db_type=3, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0002-7003-8000-000000000000'::uuid,
    'account_get_by_id',
    'Get account by primary id',
    NULL,
    $sql$SELECT * FROM public.acc_srv_account WHERE id = @id;$sql$,
    1,
    'AccountService.AuthenService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_id' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0002-7003-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'NpgsqlDbType.Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_id' AND t.db_type = 3;

-- 3. account_get_by_ids (db_type=3, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0003-7003-8000-000000000000'::uuid,
    'account_get_by_ids',
    'Get accounts by list of ids',
    NULL,
    $sql$SELECT e.*
FROM public.acc_srv_account e
JOIN (SELECT unnest(@ids::uuid[]) AS id) c ON e.id = c.id;$sql$,
    1,
    'AccountService.AuthenService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_ids' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0003-7003-8001-000000000001'::uuid, 'Parameter @ids', 'ids', -2147483621, 'NpgsqlDbType.Array|Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_ids' AND t.db_type = 3;

-- 4. account_get_by_username_or_phone_number_or_email (db_type=3, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0004-7003-8000-000000000000'::uuid,
    'account_get_by_username_or_phone_number_or_email',
    'Get accounts matching username, phone_number, or email',
    NULL,
    $sql$SELECT *
FROM public.acc_srv_account
WHERE (LOWER(username) = LOWER(@username)
    OR LOWER(phone_number) = LOWER(@phone_number)
    OR LOWER(email) = LOWER(@email));$sql$,
    1,
    'AccountService.AuthenService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_username_or_phone_number_or_email' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0004-7003-8001-000000000001'::uuid, 'Parameter @username', 'username', 22, 'NpgsqlDbType.Varchar', 0),
    ('01960000-0004-7003-8001-000000000002'::uuid, 'Parameter @phone_number', 'phone_number', 22, 'NpgsqlDbType.Varchar', 1),
    ('01960000-0004-7003-8001-000000000003'::uuid, 'Parameter @email', 'email', 22, 'NpgsqlDbType.Varchar', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_username_or_phone_number_or_email' AND t.db_type = 3;

-- 5. account_get_by_username_and_password (db_type=3, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0005-7003-8000-000000000000'::uuid,
    'account_get_by_username_and_password',
    'Authenticate account by username/phone and password',
    NULL,
    $sql$SELECT *
FROM public.acc_srv_account
WHERE ((LOWER(username) = LOWER(@username)) OR (phone_number = @username))
  AND password = @password;$sql$,
    1,
    'AccountService.AuthenService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_username_and_password' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0005-7003-8001-000000000001'::uuid, 'Parameter @username', 'username', 22, 'NpgsqlDbType.Varchar', 0),
    ('01960000-0005-7003-8001-000000000002'::uuid, 'Parameter @password', 'password', 22, 'NpgsqlDbType.Varchar', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_username_and_password' AND t.db_type = 3;

-- 6. account_update_status (db_type=3, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0006-7003-8000-000000000000'::uuid,
    'account_update_status',
    'Update account status',
    NULL,
    $sql$UPDATE public.acc_srv_account
SET status = @status, updated_at = COALESCE(@updated_at, NOW())
WHERE id = @id;$sql$,
    1,
    'AccountService.AccountService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_update_status' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0006-7003-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'NpgsqlDbType.Uuid', 0),
    ('01960000-0006-7003-8001-000000000002'::uuid, 'Parameter @status', 'status', 9, 'NpgsqlDbType.Integer', 1),
    ('01960000-0006-7003-8001-000000000003'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'NpgsqlDbType.TimestampTz', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_update_status' AND t.db_type = 3;

-- 7. account_update_password (db_type=3, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0007-7003-8000-000000000000'::uuid,
    'account_update_password',
    'Update account password',
    NULL,
    $sql$UPDATE public.acc_srv_account
SET password = @password, updated_at = COALESCE(@updated_at, NOW())
WHERE id = @id;$sql$,
    1,
    'AccountService.AccountService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_update_password' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0007-7003-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'NpgsqlDbType.Uuid', 0),
    ('01960000-0007-7003-8001-000000000002'::uuid, 'Parameter @password', 'password', 22, 'NpgsqlDbType.Varchar', 1),
    ('01960000-0007-7003-8001-000000000003'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'NpgsqlDbType.TimestampTz', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_update_password' AND t.db_type = 3;

-- 8. account_search (db_type=3, access_mode=1)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0008-7003-8000-000000000000'::uuid,
    'account_search',
    'Search active accounts with keyword, permissions, and paging',
    NULL,
    $sql$WITH filtered AS (
    SELECT a.*
    FROM public.acc_srv_account a
    WHERE (@keyword IS NULL OR a.username ILIKE '%' || @keyword || '%' OR a.full_name ILIKE '%' || @keyword || '%')
      AND (@permissions::int[] IS NULL OR EXISTS (SELECT 1 FROM unnest(@permissions::int[]) AS p WHERE (a.permission & p) = p))
      AND a.status <> 0
)
SELECT f.*, t.total_row
FROM filtered f
CROSS JOIN (SELECT COUNT(*) AS total_row FROM filtered) t
ORDER BY f.created_at
LIMIT @page_size OFFSET (@page_index * @page_size);$sql$,
    1,
    'AccountService.AccountService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_search' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0008-7003-8001-000000000001'::uuid, 'Parameter @keyword', 'keyword', 22, 'NpgsqlDbType.Varchar', 0),
    ('01960000-0008-7003-8001-000000000002'::uuid, 'Parameter @permissions', 'permissions', -2147483639, 'NpgsqlDbType.Array|Integer', 1),
    ('01960000-0008-7003-8001-000000000003'::uuid, 'Parameter @page_size', 'page_size', 9, 'NpgsqlDbType.Integer', 2),
    ('01960000-0008-7003-8001-000000000004'::uuid, 'Parameter @page_index', 'page_index', 9, 'NpgsqlDbType.Integer', 3)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_search' AND t.db_type = 3;

-- 9. account_info_upsert (db_type=3, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0009-7003-8000-000000000000'::uuid,
    'account_info_upsert',
    'Upsert account profile info',
    NULL,
    $sql$INSERT INTO public.acc_srv_account_info (id, acc_srv_account_id, full_name, date_of_birth, gender, occupation, marital_status, bio, website, social_links, identification_number, passport_number, tax_code, company_name, company_address, status, current_lang_code, created_at, updated_at)
VALUES (@id, @acc_srv_account_id, @full_name, @date_of_birth, @gender, @occupation, @marital_status, @bio, @website, @social_links, @identification_number, @passport_number, @tax_code, @company_name, @company_address, @status, @current_lang_code, COALESCE(@created_at, NOW()), COALESCE(@updated_at, NOW()))
ON CONFLICT (id) DO UPDATE SET
    full_name = EXCLUDED.full_name,
    date_of_birth = EXCLUDED.date_of_birth,
    gender = EXCLUDED.gender,
    occupation = EXCLUDED.occupation,
    marital_status = EXCLUDED.marital_status,
    bio = EXCLUDED.bio,
    website = EXCLUDED.website,
    social_links = EXCLUDED.social_links,
    identification_number = EXCLUDED.identification_number,
    passport_number = EXCLUDED.passport_number,
    tax_code = EXCLUDED.tax_code,
    company_name = EXCLUDED.company_name,
    company_address = EXCLUDED.company_address,
    status = EXCLUDED.status,
    current_lang_code = EXCLUDED.current_lang_code,
    updated_at = EXCLUDED.updated_at;$sql$,
    1,
    'AccountService.AccountInfoService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_upsert' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0009-7003-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'NpgsqlDbType.Uuid', 0),
    ('01960000-0009-7003-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 27, 'NpgsqlDbType.Uuid', 1),
    ('01960000-0009-7003-8001-000000000003'::uuid, 'Parameter @full_name', 'full_name', 22, 'NpgsqlDbType.Varchar', 2),
    ('01960000-0009-7003-8001-000000000004'::uuid, 'Parameter @date_of_birth', 'date_of_birth', 7, 'NpgsqlDbType.Date', 3),
    ('01960000-0009-7003-8001-000000000005'::uuid, 'Parameter @gender', 'gender', 9, 'NpgsqlDbType.Integer', 4),
    ('01960000-0009-7003-8001-000000000006'::uuid, 'Parameter @occupation', 'occupation', 22, 'NpgsqlDbType.Varchar', 5),
    ('01960000-0009-7003-8001-000000000007'::uuid, 'Parameter @marital_status', 'marital_status', 22, 'NpgsqlDbType.Varchar', 6),
    ('01960000-0009-7003-8001-000000000008'::uuid, 'Parameter @bio', 'bio', 19, 'NpgsqlDbType.Text', 7),
    ('01960000-0009-7003-8001-000000000009'::uuid, 'Parameter @website', 'website', 22, 'NpgsqlDbType.Varchar', 8),
    ('01960000-0009-7003-8001-00000000000a'::uuid, 'Parameter @social_links', 'social_links', 19, 'NpgsqlDbType.Text', 9),
    ('01960000-0009-7003-8001-00000000000b'::uuid, 'Parameter @identification_number', 'identification_number', 22, 'NpgsqlDbType.Varchar', 10),
    ('01960000-0009-7003-8001-00000000000c'::uuid, 'Parameter @passport_number', 'passport_number', 22, 'NpgsqlDbType.Varchar', 11),
    ('01960000-0009-7003-8001-00000000000d'::uuid, 'Parameter @tax_code', 'tax_code', 22, 'NpgsqlDbType.Varchar', 12),
    ('01960000-0009-7003-8001-00000000000e'::uuid, 'Parameter @company_name', 'company_name', 22, 'NpgsqlDbType.Varchar', 13),
    ('01960000-0009-7003-8001-00000000000f'::uuid, 'Parameter @company_address', 'company_address', 22, 'NpgsqlDbType.Varchar', 14),
    ('01960000-0009-7003-8001-000000000010'::uuid, 'Parameter @status', 'status', 9, 'NpgsqlDbType.Integer', 15),
    ('01960000-0009-7003-8001-000000000011'::uuid, 'Parameter @current_lang_code', 'current_lang_code', 22, 'NpgsqlDbType.Varchar', 16),
    ('01960000-0009-7003-8001-000000000012'::uuid, 'Parameter @created_at', 'created_at', 26, 'NpgsqlDbType.TimestampTz', 17),
    ('01960000-0009-7003-8001-000000000013'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'NpgsqlDbType.TimestampTz', 18)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_upsert' AND t.db_type = 3;

-- 10. account_info_active_get_by_id (db_type=3, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000a-7003-8000-000000000000'::uuid,
    'account_info_active_get_by_id',
    'Get active account info by account id',
    NULL,
    $sql$SELECT * FROM public.acc_srv_account_info WHERE acc_srv_account_id = @account_id AND status = 1;$sql$,
    1,
    'AccountService.AuthenService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_active_get_by_id' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000a-7003-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 27, 'NpgsqlDbType.Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_active_get_by_id' AND t.db_type = 3;

-- 11. account_info_active_get_by_ids (db_type=3, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000b-7003-8000-000000000000'::uuid,
    'account_info_active_get_by_ids',
    'Get active account info by account ids',
    NULL,
    $sql$SELECT e.*
FROM public.acc_srv_account_info e
JOIN (SELECT unnest(@account_ids::uuid[]) AS account_id) c ON e.acc_srv_account_id = c.account_id
WHERE e.status = 1;$sql$,
    1,
    'HCare.AccountService.AuthenticationService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_active_get_by_ids' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000b-7003-8001-000000000001'::uuid, 'Parameter @account_ids', 'account_ids', -2147483621, 'NpgsqlDbType.Array|Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_active_get_by_ids' AND t.db_type = 3;

-- 12. account_address_upsert (db_type=3, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000c-7003-8000-000000000000'::uuid,
    'account_address_upsert',
    'Upsert account address',
    NULL,
    $sql$INSERT INTO public.acc_srv_account_address (id, acc_srv_account_id, country_id, province_id, district_id, ward_id, address_line, address_type, province_code, created_at, updated_at)
VALUES (@id, @acc_srv_account_id, @country_id, @province_id, @district_id, @ward_id, @address_line, @address_type, @province_code, COALESCE(@created_at, NOW()), COALESCE(@updated_at, NOW()))
ON CONFLICT (id) DO UPDATE SET
    country_id = EXCLUDED.country_id,
    province_id = EXCLUDED.province_id,
    district_id = EXCLUDED.district_id,
    ward_id = EXCLUDED.ward_id,
    address_line = EXCLUDED.address_line,
    address_type = EXCLUDED.address_type,
    province_code = EXCLUDED.province_code,
    updated_at = EXCLUDED.updated_at;$sql$,
    1,
    'AccountService.AccountInfoService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_address_upsert' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000c-7003-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'NpgsqlDbType.Uuid', 0),
    ('01960000-000c-7003-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 27, 'NpgsqlDbType.Uuid', 1),
    ('01960000-000c-7003-8001-000000000003'::uuid, 'Parameter @country_id', 'country_id', 27, 'NpgsqlDbType.Uuid', 2),
    ('01960000-000c-7003-8001-000000000004'::uuid, 'Parameter @province_id', 'province_id', 27, 'NpgsqlDbType.Uuid', 3),
    ('01960000-000c-7003-8001-000000000005'::uuid, 'Parameter @district_id', 'district_id', 27, 'NpgsqlDbType.Uuid', 4),
    ('01960000-000c-7003-8001-000000000006'::uuid, 'Parameter @ward_id', 'ward_id', 27, 'NpgsqlDbType.Uuid', 5),
    ('01960000-000c-7003-8001-000000000007'::uuid, 'Parameter @address_line', 'address_line', 19, 'NpgsqlDbType.Text', 6),
    ('01960000-000c-7003-8001-000000000008'::uuid, 'Parameter @address_type', 'address_type', 9, 'NpgsqlDbType.Integer', 7),
    ('01960000-000c-7003-8001-000000000009'::uuid, 'Parameter @province_code', 'province_code', 22, 'NpgsqlDbType.Varchar', 8),
    ('01960000-000c-7003-8001-00000000000a'::uuid, 'Parameter @created_at', 'created_at', 26, 'NpgsqlDbType.TimestampTz', 9),
    ('01960000-000c-7003-8001-00000000000b'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'NpgsqlDbType.TimestampTz', 10)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_address_upsert' AND t.db_type = 3;

-- 13. account_addresses_get_by_ids (db_type=3, access_mode=1)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000d-7003-8000-000000000000'::uuid,
    'account_addresses_get_by_ids',
    'Get account addresses by address ids',
    NULL,
    $sql$SELECT e.*
FROM public.acc_srv_account_address e
JOIN (SELECT unnest(@ids::uuid[]) AS id) c ON e.id = c.id;$sql$,
    1,
    'HCare.AccountService.AccountInfoService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_addresses_get_by_ids' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000d-7003-8001-000000000001'::uuid, 'Parameter @ids', 'ids', -2147483621, 'NpgsqlDbType.Array|Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_addresses_get_by_ids' AND t.db_type = 3;

-- 14. account_addresses_default_get_by_account_ids (db_type=3, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000e-7003-8000-000000000000'::uuid,
    'account_addresses_default_get_by_account_ids',
    'Get default addresses by account ids',
    NULL,
    $sql$SELECT e.*
FROM public.acc_srv_account_address e
JOIN (SELECT unnest(@account_ids::uuid[]) AS account_id) c ON e.acc_srv_account_id = c.account_id
WHERE e.address_type = 1;$sql$,
    1,
    'HCare.AccountService.AuthenticationService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_addresses_default_get_by_account_ids' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000e-7003-8001-000000000001'::uuid, 'Parameter @account_ids', 'account_ids', -2147483621, 'NpgsqlDbType.Array|Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_addresses_default_get_by_account_ids' AND t.db_type = 3;

-- 15. account_login_upsert (db_type=3, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000f-7003-8000-000000000000'::uuid,
    'account_login_upsert',
    'Upsert active login session',
    NULL,
    $sql$INSERT INTO public.acc_srv_account_login (id, acc_srv_account_id, username, password, auth_type, login_type, full_name, phone_number, device_id, token, refresh_token, permission, session_id, minute_expire, token_status, avatar_url, email, refresh_token_date, last_sync_date, created_at, updated_at)
VALUES (@id, @acc_srv_account_id, @username, @password, @auth_type, @login_type, @full_name, @phone_number, @device_id, @token, @refresh_token, @permission, @session_id, @minute_expire, @token_status, @avatar_url, @email, @refresh_token_date, COALESCE(@last_sync_date, NOW()), COALESCE(@created_at, NOW()), COALESCE(@updated_at, NOW()))
ON CONFLICT (id) DO UPDATE SET
    token = EXCLUDED.token,
    refresh_token = EXCLUDED.refresh_token,
    permission = EXCLUDED.permission,
    minute_expire = EXCLUDED.minute_expire,
    token_status = EXCLUDED.token_status,
    refresh_token_date = EXCLUDED.refresh_token_date,
    last_sync_date = EXCLUDED.last_sync_date,
    updated_at = EXCLUDED.updated_at;$sql$,
    1,
    'AccountService.AuthenService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_upsert' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000f-7003-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'NpgsqlDbType.Uuid', 0),
    ('01960000-000f-7003-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 27, 'NpgsqlDbType.Uuid', 1),
    ('01960000-000f-7003-8001-000000000003'::uuid, 'Parameter @username', 'username', 22, 'NpgsqlDbType.Varchar', 2),
    ('01960000-000f-7003-8001-000000000004'::uuid, 'Parameter @password', 'password', 22, 'NpgsqlDbType.Varchar', 3),
    ('01960000-000f-7003-8001-000000000005'::uuid, 'Parameter @auth_type', 'auth_type', 9, 'NpgsqlDbType.Integer', 4),
    ('01960000-000f-7003-8001-000000000006'::uuid, 'Parameter @login_type', 'login_type', 9, 'NpgsqlDbType.Integer', 5),
    ('01960000-000f-7003-8001-000000000007'::uuid, 'Parameter @full_name', 'full_name', 22, 'NpgsqlDbType.Varchar', 6),
    ('01960000-000f-7003-8001-000000000008'::uuid, 'Parameter @phone_number', 'phone_number', 22, 'NpgsqlDbType.Varchar', 7),
    ('01960000-000f-7003-8001-000000000009'::uuid, 'Parameter @device_id', 'device_id', 22, 'NpgsqlDbType.Varchar', 8),
    ('01960000-000f-7003-8001-00000000000a'::uuid, 'Parameter @token', 'token', 19, 'NpgsqlDbType.Text', 9),
    ('01960000-000f-7003-8001-00000000000b'::uuid, 'Parameter @refresh_token', 'refresh_token', 19, 'NpgsqlDbType.Text', 10),
    ('01960000-000f-7003-8001-00000000000c'::uuid, 'Parameter @permission', 'permission', 9, 'NpgsqlDbType.Integer', 11),
    ('01960000-000f-7003-8001-00000000000d'::uuid, 'Parameter @session_id', 'session_id', 22, 'NpgsqlDbType.Varchar', 12),
    ('01960000-000f-7003-8001-00000000000e'::uuid, 'Parameter @minute_expire', 'minute_expire', 9, 'NpgsqlDbType.Integer', 13),
    ('01960000-000f-7003-8001-00000000000f'::uuid, 'Parameter @token_status', 'token_status', 9, 'NpgsqlDbType.Integer', 14),
    ('01960000-000f-7003-8001-000000000010'::uuid, 'Parameter @avatar_url', 'avatar_url', 22, 'NpgsqlDbType.Varchar', 15),
    ('01960000-000f-7003-8001-000000000011'::uuid, 'Parameter @email', 'email', 22, 'NpgsqlDbType.Varchar', 16),
    ('01960000-000f-7003-8001-000000000012'::uuid, 'Parameter @refresh_token_date', 'refresh_token_date', 26, 'NpgsqlDbType.TimestampTz', 17),
    ('01960000-000f-7003-8001-000000000013'::uuid, 'Parameter @last_sync_date', 'last_sync_date', 26, 'NpgsqlDbType.TimestampTz', 18),
    ('01960000-000f-7003-8001-000000000014'::uuid, 'Parameter @created_at', 'created_at', 26, 'NpgsqlDbType.TimestampTz', 19),
    ('01960000-000f-7003-8001-000000000015'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'NpgsqlDbType.TimestampTz', 20)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_upsert' AND t.db_type = 3;

-- 16. account_login_info_get_by_session_id (db_type=3, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0010-7003-8000-000000000000'::uuid,
    'account_login_info_get_by_session_id',
    'Get login session by session_id',
    NULL,
    $sql$SELECT * FROM public.acc_srv_account_login WHERE session_id = @session_id;$sql$,
    1,
    'AccountService.AuthenService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_get_by_session_id' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0010-7003-8001-000000000001'::uuid, 'Parameter @session_id', 'session_id', 22, 'NpgsqlDbType.Varchar', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_info_get_by_session_id' AND t.db_type = 3;

-- 17. account_login_info_get_by_refresh_token (db_type=3, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0011-7003-8000-000000000000'::uuid,
    'account_login_info_get_by_refresh_token',
    'Get login session by refresh_token',
    NULL,
    $sql$SELECT * FROM public.acc_srv_account_login WHERE refresh_token = @refresh_token;$sql$,
    1,
    'AccountService.AuthenService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_get_by_refresh_token' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0011-7003-8001-000000000001'::uuid, 'Parameter @refresh_token', 'refresh_token', 19, 'NpgsqlDbType.Text', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_info_get_by_refresh_token' AND t.db_type = 3;

-- 18. account_login_logout_by_session_id (db_type=3, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0012-7003-8000-000000000000'::uuid,
    'account_login_logout_by_session_id',
    'Invalidate login session by session_id',
    NULL,
    $sql$UPDATE public.acc_srv_account_login
SET token_status = 0, updated_at = COALESCE(@updated_at, NOW())
WHERE session_id = @session_id;$sql$,
    1,
    'AccountService.AuthenService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_logout_by_session_id' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0012-7003-8001-000000000001'::uuid, 'Parameter @session_id', 'session_id', 22, 'NpgsqlDbType.Varchar', 0),
    ('01960000-0012-7003-8001-000000000002'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'NpgsqlDbType.TimestampTz', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_logout_by_session_id' AND t.db_type = 3;

-- 19. account_login_hist_insert (db_type=3, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0013-7003-8000-000000000000'::uuid,
    'account_login_hist_insert',
    'Insert login history record',
    NULL,
    $sql$INSERT INTO public.acc_srv_account_login_hist (id, acc_srv_account_id, username, password, auth_type, login_type, full_name, phone_number, device_id, token, refresh_token, permission, session_id, minute_expire, token_status, avatar_url, email, refresh_token_date, last_sync_date, created_at, updated_at)
SELECT @id, @acc_srv_account_id, @username, @password, @auth_type, @login_type, @full_name, @phone_number, @device_id, @token, @refresh_token, @permission, @session_id, @minute_expire, @token_status, @avatar_url, @email, @refresh_token_date, COALESCE(@last_sync_date, NOW()), COALESCE(@created_at, NOW()), COALESCE(@updated_at, NOW())
WHERE NOT EXISTS (SELECT 1 FROM public.acc_srv_account_login_hist h WHERE h.id = @id);$sql$,
    1,
    'AccountService.AuthenService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_hist_insert' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0013-7003-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'NpgsqlDbType.Uuid', 0),
    ('01960000-0013-7003-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 27, 'NpgsqlDbType.Uuid', 1),
    ('01960000-0013-7003-8001-000000000003'::uuid, 'Parameter @username', 'username', 22, 'NpgsqlDbType.Varchar', 2),
    ('01960000-0013-7003-8001-000000000004'::uuid, 'Parameter @password', 'password', 22, 'NpgsqlDbType.Varchar', 3),
    ('01960000-0013-7003-8001-000000000005'::uuid, 'Parameter @auth_type', 'auth_type', 9, 'NpgsqlDbType.Integer', 4),
    ('01960000-0013-7003-8001-000000000006'::uuid, 'Parameter @login_type', 'login_type', 9, 'NpgsqlDbType.Integer', 5),
    ('01960000-0013-7003-8001-000000000007'::uuid, 'Parameter @full_name', 'full_name', 22, 'NpgsqlDbType.Varchar', 6),
    ('01960000-0013-7003-8001-000000000008'::uuid, 'Parameter @phone_number', 'phone_number', 22, 'NpgsqlDbType.Varchar', 7),
    ('01960000-0013-7003-8001-000000000009'::uuid, 'Parameter @device_id', 'device_id', 22, 'NpgsqlDbType.Varchar', 8),
    ('01960000-0013-7003-8001-00000000000a'::uuid, 'Parameter @token', 'token', 19, 'NpgsqlDbType.Text', 9),
    ('01960000-0013-7003-8001-00000000000b'::uuid, 'Parameter @refresh_token', 'refresh_token', 19, 'NpgsqlDbType.Text', 10),
    ('01960000-0013-7003-8001-00000000000c'::uuid, 'Parameter @permission', 'permission', 9, 'NpgsqlDbType.Integer', 11),
    ('01960000-0013-7003-8001-00000000000d'::uuid, 'Parameter @session_id', 'session_id', 22, 'NpgsqlDbType.Varchar', 12),
    ('01960000-0013-7003-8001-00000000000e'::uuid, 'Parameter @minute_expire', 'minute_expire', 9, 'NpgsqlDbType.Integer', 13),
    ('01960000-0013-7003-8001-00000000000f'::uuid, 'Parameter @token_status', 'token_status', 9, 'NpgsqlDbType.Integer', 14),
    ('01960000-0013-7003-8001-000000000010'::uuid, 'Parameter @avatar_url', 'avatar_url', 22, 'NpgsqlDbType.Varchar', 15),
    ('01960000-0013-7003-8001-000000000011'::uuid, 'Parameter @email', 'email', 22, 'NpgsqlDbType.Varchar', 16),
    ('01960000-0013-7003-8001-000000000012'::uuid, 'Parameter @refresh_token_date', 'refresh_token_date', 26, 'NpgsqlDbType.TimestampTz', 17),
    ('01960000-0013-7003-8001-000000000013'::uuid, 'Parameter @last_sync_date', 'last_sync_date', 26, 'NpgsqlDbType.TimestampTz', 18),
    ('01960000-0013-7003-8001-000000000014'::uuid, 'Parameter @created_at', 'created_at', 26, 'NpgsqlDbType.TimestampTz', 19),
    ('01960000-0013-7003-8001-000000000015'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'NpgsqlDbType.TimestampTz', 20)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_hist_insert' AND t.db_type = 3;

-- 20. account_group_upsert (db_type=3, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0014-7003-8000-000000000000'::uuid,
    'account_group_upsert',
    'Upsert account group membership',
    NULL,
    $sql$INSERT INTO public.acc_srv_account_group (id, acc_srv_account_leader_id, acc_srv_account_member, group_name, group_type, created_at, updated_at)
VALUES (@id, @acc_srv_account_leader_id, @acc_srv_account_member, @group_name, @group_type, COALESCE(@created_at, NOW()), COALESCE(@updated_at, NOW()))
ON CONFLICT (id, acc_srv_account_leader_id, acc_srv_account_member) DO UPDATE SET
    group_name = EXCLUDED.group_name,
    group_type = EXCLUDED.group_type,
    updated_at = EXCLUDED.updated_at;$sql$,
    1,
    'AccountService.AccountGroupService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_upsert' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0014-7003-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'NpgsqlDbType.Uuid', 0),
    ('01960000-0014-7003-8001-000000000002'::uuid, 'Parameter @acc_srv_account_leader_id', 'acc_srv_account_leader_id', 27, 'NpgsqlDbType.Uuid', 1),
    ('01960000-0014-7003-8001-000000000003'::uuid, 'Parameter @acc_srv_account_member', 'acc_srv_account_member', 27, 'NpgsqlDbType.Uuid', 2),
    ('01960000-0014-7003-8001-000000000004'::uuid, 'Parameter @group_name', 'group_name', 22, 'NpgsqlDbType.Varchar', 3),
    ('01960000-0014-7003-8001-000000000005'::uuid, 'Parameter @group_type', 'group_type', 9, 'NpgsqlDbType.Integer', 4),
    ('01960000-0014-7003-8001-000000000006'::uuid, 'Parameter @created_at', 'created_at', 26, 'NpgsqlDbType.TimestampTz', 5),
    ('01960000-0014-7003-8001-000000000007'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'NpgsqlDbType.TimestampTz', 6)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_upsert' AND t.db_type = 3;

-- 21. account_group_get_by_group_ids (db_type=3, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0015-7003-8000-000000000000'::uuid,
    'account_group_get_by_group_ids',
    'Get account groups by group_ids with paging',
    NULL,
    $sql$SELECT e.*
FROM public.acc_srv_account_group e
JOIN (SELECT unnest(@group_ids::uuid[]) AS id) c ON e.id = c.id
ORDER BY e.id, e.created_at
LIMIT @page_size OFFSET (@page_index * @page_size);$sql$,
    1,
    'AccountService.AccountGroupService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_get_by_group_ids' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0015-7003-8001-000000000001'::uuid, 'Parameter @group_ids', 'group_ids', -2147483621, 'NpgsqlDbType.Array|Uuid', 0),
    ('01960000-0015-7003-8001-000000000002'::uuid, 'Parameter @page_size', 'page_size', 9, 'NpgsqlDbType.Integer', 1),
    ('01960000-0015-7003-8001-000000000003'::uuid, 'Parameter @page_index', 'page_index', 9, 'NpgsqlDbType.Integer', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_get_by_group_ids' AND t.db_type = 3;

-- 22. account_group_delete_member (db_type=3, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0016-7003-8000-000000000000'::uuid,
    'account_group_delete_member',
    'Delete account group member or group entry',
    NULL,
    $sql$DELETE FROM public.acc_srv_account_group
WHERE id = @id AND acc_srv_account_leader_id = @acc_srv_account_leader_id AND acc_srv_account_member = @acc_srv_account_member;$sql$,
    1,
    'AccountService.AccountGroupService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_delete_member' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0016-7003-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'NpgsqlDbType.Uuid', 0),
    ('01960000-0016-7003-8001-000000000002'::uuid, 'Parameter @acc_srv_account_leader_id', 'acc_srv_account_leader_id', 27, 'NpgsqlDbType.Uuid', 1),
    ('01960000-0016-7003-8001-000000000003'::uuid, 'Parameter @acc_srv_account_member', 'acc_srv_account_member', 27, 'NpgsqlDbType.Uuid', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_delete_member' AND t.db_type = 3;

-- 23. account_permission_controller_upsert (db_type=3, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0017-7003-8000-000000000000'::uuid,
    'account_permission_controller_upsert',
    'Upsert permission controller metadata',
    NULL,
    $sql$INSERT INTO public.acc_srv_account_permission_controller (host_code, version_id, code, permission, description, required_permission, created_at, updated_at)
VALUES (@host_code, @version_id, @code, @permission, @description, @required_permission, COALESCE(@created_at, NOW()), COALESCE(@updated_at, NOW()))
ON CONFLICT (host_code, code) DO UPDATE SET
    version_id = EXCLUDED.version_id,
    permission = EXCLUDED.permission,
    description = EXCLUDED.description,
    required_permission = EXCLUDED.required_permission,
    updated_at = EXCLUDED.updated_at;$sql$,
    1,
    'AccountService.AccountPermissionService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_controller_upsert' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0017-7003-8001-000000000001'::uuid, 'Parameter @host_code', 'host_code', 22, 'NpgsqlDbType.Varchar', 0),
    ('01960000-0017-7003-8001-000000000002'::uuid, 'Parameter @version_id', 'version_id', 27, 'NpgsqlDbType.Uuid', 1),
    ('01960000-0017-7003-8001-000000000003'::uuid, 'Parameter @code', 'code', 22, 'NpgsqlDbType.Varchar', 2),
    ('01960000-0017-7003-8001-000000000004'::uuid, 'Parameter @permission', 'permission', 9, 'NpgsqlDbType.Integer', 3),
    ('01960000-0017-7003-8001-000000000005'::uuid, 'Parameter @description', 'description', 19, 'NpgsqlDbType.Text', 4),
    ('01960000-0017-7003-8001-000000000006'::uuid, 'Parameter @required_permission', 'required_permission', 9, 'NpgsqlDbType.Integer', 5),
    ('01960000-0017-7003-8001-000000000007'::uuid, 'Parameter @created_at', 'created_at', 26, 'NpgsqlDbType.TimestampTz', 6),
    ('01960000-0017-7003-8001-000000000008'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'NpgsqlDbType.TimestampTz', 7)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_controller_upsert' AND t.db_type = 3;

-- 24. account_permission_controller_get_by_codes (db_type=3, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0018-7003-8000-000000000000'::uuid,
    'account_permission_controller_get_by_codes',
    'Get permission controllers by codes',
    NULL,
    $sql$SELECT e.*
FROM public.acc_srv_account_permission_controller e
JOIN (SELECT unnest(@codes::varchar[]) AS code) c ON e.code = c.code;$sql$,
    1,
    'AccountService.AccountPermissionService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_controller_get_by_codes' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0018-7003-8001-000000000001'::uuid, 'Parameter @codes', 'codes', -2147483626, 'NpgsqlDbType.Array|Varchar', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_controller_get_by_codes' AND t.db_type = 3;

-- 25. account_exception_controller_delete_old_version_by_host_code (db_type=3, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0019-7003-8000-000000000000'::uuid,
    'account_exception_controller_delete_old_version_by_host_code',
    'Delete outdated permission controllers for host_code',
    NULL,
    $sql$DELETE FROM public.acc_srv_account_permission_controller
WHERE host_code = @host_code AND version_id <> @version_id;$sql$,
    1,
    'AccountService.AccountPermissionService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_delete_old_version_by_host_code' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0019-7003-8001-000000000001'::uuid, 'Parameter @host_code', 'host_code', 22, 'NpgsqlDbType.Varchar', 0),
    ('01960000-0019-7003-8001-000000000002'::uuid, 'Parameter @version_id', 'version_id', 27, 'NpgsqlDbType.Uuid', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_delete_old_version_by_host_code' AND t.db_type = 3;

-- 26. account_permission_exception_upsert (db_type=3, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001a-7003-8000-000000000000'::uuid,
    'account_permission_exception_upsert',
    'Upsert account permission exception',
    NULL,
    $sql$INSERT INTO public.acc_srv_account_permission_exception (acc_srv_account_id, acc_srv_account_permission_controller_code, access_permission, created_at, updated_at)
VALUES (@acc_srv_account_id, @acc_srv_account_permission_controller_code, @access_permission, COALESCE(@created_at, NOW()), COALESCE(@updated_at, NOW()))
ON CONFLICT (acc_srv_account_id, acc_srv_account_permission_controller_code) DO UPDATE SET
    access_permission = EXCLUDED.access_permission,
    updated_at = EXCLUDED.updated_at;$sql$,
    1,
    'AccountService.AccountPermissionService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_upsert' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001a-7003-8001-000000000001'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 27, 'NpgsqlDbType.Uuid', 0),
    ('01960000-001a-7003-8001-000000000002'::uuid, 'Parameter @acc_srv_account_permission_controller_code', 'acc_srv_account_permission_controller_code', 22, 'NpgsqlDbType.Varchar', 1),
    ('01960000-001a-7003-8001-000000000003'::uuid, 'Parameter @access_permission', 'access_permission', 9, 'NpgsqlDbType.Integer', 2),
    ('01960000-001a-7003-8001-000000000004'::uuid, 'Parameter @created_at', 'created_at', 26, 'NpgsqlDbType.TimestampTz', 3),
    ('01960000-001a-7003-8001-000000000005'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'NpgsqlDbType.TimestampTz', 4)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_exception_upsert' AND t.db_type = 3;

-- 27. account_exception_controller_get_by_account_id (db_type=3, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001b-7003-8000-000000000000'::uuid,
    'account_exception_controller_get_by_account_id',
    'Get permission exceptions by account_id',
    NULL,
    $sql$SELECT * FROM public.acc_srv_account_permission_exception WHERE acc_srv_account_id = @account_id;$sql$,
    1,
    'AccountService.AccountPermissionService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_get_by_account_id' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001b-7003-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 27, 'NpgsqlDbType.Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_get_by_account_id' AND t.db_type = 3;

-- 28. account_exception_controller_get_by_account_id_and_controller_codes (db_type=3, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001c-7003-8000-000000000000'::uuid,
    'account_exception_controller_get_by_account_id_and_controller_codes',
    'Get permission exceptions by account_id and controller_codes',
    NULL,
    $sql$SELECT e.*
FROM public.acc_srv_account_permission_exception e
JOIN (SELECT unnest(@controller_codes::varchar[]) AS code) c ON e.acc_srv_account_permission_controller_code = c.code
WHERE e.acc_srv_account_id = @account_id;$sql$,
    1,
    'AccountService.AccountPermissionService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_get_by_account_id_and_controller_codes' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001c-7003-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 27, 'NpgsqlDbType.Uuid', 0),
    ('01960000-001c-7003-8001-000000000002'::uuid, 'Parameter @controller_codes', 'controller_codes', -2147483626, 'NpgsqlDbType.Array|Varchar', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_get_by_account_id_and_controller_codes' AND t.db_type = 3;

-- 29. account_group_permission_get_list_code_by_group_ids (db_type=3, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001d-7003-8000-000000000000'::uuid,
    'account_group_permission_get_list_code_by_group_ids',
    'Get distinct permission controller codes by group_ids',
    NULL,
    $sql$SELECT DISTINCT ON (acc_srv_account_permission_controller_code) *
FROM public.acc_srv_account_group_permission_controller
WHERE acc_srv_account_group_id = ANY(@group_ids::uuid[])
ORDER BY acc_srv_account_permission_controller_code, created_at DESC;$sql$,
    1,
    'HCare.AccountService.PermissionControllerService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_permission_get_list_code_by_group_ids' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001d-7003-8001-000000000001'::uuid, 'Parameter @group_ids', 'group_ids', -2147483621, 'NpgsqlDbType.Array|Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_permission_get_list_code_by_group_ids' AND t.db_type = 3;

-- 30. account_login_info_to_hist (db_type=3, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001e-7003-8000-000000000000'::uuid,
    'account_login_info_to_hist',
    'Archive expired or logged-out login rows into login_hist',
    NULL,
    $sql$WITH moved AS (
    DELETE FROM public.acc_srv_account_login
    WHERE token_status = 0 OR refresh_token_date < NOW()
    RETURNING *
)
INSERT INTO public.acc_srv_account_login_hist
SELECT * FROM moved;
UPDATE public.acc_srv_account_login SET last_sync_date = NOW();$sql$,
    1,
    'AccountService.AuthenService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_to_hist' AND db_type = 3);

-- 31. account_permission_exception_delete_orphaned (db_type=3, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001f-7003-8000-000000000000'::uuid,
    'account_permission_exception_delete_orphaned',
    'Delete orphaned permission exception rows',
    NULL,
    $sql$DELETE FROM public.acc_srv_account_permission_exception e
WHERE NOT EXISTS (
    SELECT 1 FROM public.acc_srv_account_permission_controller c
    WHERE c.code = e.acc_srv_account_permission_controller_code
);$sql$,
    1,
    'AccountService.AccountPermissionService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_delete_orphaned' AND db_type = 3);

-- 32. account_permission_exception_reconcile (db_type=3, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0020-7003-8000-000000000000'::uuid,
    'account_permission_exception_reconcile',
    'Reconcile redundant permission exceptions matching controller bitmask',
    NULL,
    $sql$DELETE FROM public.acc_srv_account_permission_exception e
USING public.acc_srv_account a, public.acc_srv_account_permission_controller c
WHERE e.acc_srv_account_id = a.id
  AND e.acc_srv_account_permission_controller_code = c.code
  AND c.code = ANY(@controller_codes::varchar[])
  AND (
      (
          (COALESCE(a.permission, 0) & c.permission) <> 0
          AND (c.required_permission IS NULL OR c.required_permission = 0 OR (COALESCE(a.permission, 0) & c.required_permission) <> 0)
          AND e.access_permission = @enable_access
      )
      OR
      (
          (
              (COALESCE(a.permission, 0) & c.permission) = 0
              OR (c.required_permission IS NOT NULL AND c.required_permission <> 0 AND (COALESCE(a.permission, 0) & c.required_permission) = 0)
          )
          AND e.access_permission = @disable_access
      )
  );$sql$,
    1,
    'AccountService.AccountPermissionService',
    3,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_reconcile' AND db_type = 3);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0020-7003-8001-000000000001'::uuid, 'Parameter @controller_codes', 'controller_codes', -2147483626, 'NpgsqlDbType.Array|Varchar', 0),
    ('01960000-0020-7003-8001-000000000002'::uuid, 'Parameter @enable_access', 'enable_access', 9, 'NpgsqlDbType.Integer', 1),
    ('01960000-0020-7003-8001-000000000003'::uuid, 'Parameter @disable_access', 'disable_access', 9, 'NpgsqlDbType.Integer', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_exception_reconcile' AND t.db_type = 3;

-- 1. account_insert (db_type=8, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0001-7008-8000-000000000000'::uuid,
    'account_insert',
    'Insert new account record',
    NULL,
    $sql$INSERT INTO public.acc_srv_account (id, username, password, full_name, phone_number, avatar_url, permission, email, status, created_at, updated_at)
VALUES (@id, @username, @password, @full_name, @phone_number, @avatar_url, @permission, @email, @status, COALESCE(@created_at, NOW()), COALESCE(@updated_at, NOW()))
ON CONFLICT (id) DO UPDATE SET
    username = EXCLUDED.username,
    password = EXCLUDED.password,
    full_name = EXCLUDED.full_name,
    phone_number = EXCLUDED.phone_number,
    avatar_url = EXCLUDED.avatar_url,
    permission = EXCLUDED.permission,
    email = EXCLUDED.email,
    status = EXCLUDED.status,
    updated_at = EXCLUDED.updated_at;$sql$,
    1,
    'AccountService.AuthenticationService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_insert' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0001-7008-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'NpgsqlDbType.Uuid', 0),
    ('01960000-0001-7008-8001-000000000002'::uuid, 'Parameter @username', 'username', 22, 'NpgsqlDbType.Varchar', 1),
    ('01960000-0001-7008-8001-000000000003'::uuid, 'Parameter @password', 'password', 22, 'NpgsqlDbType.Varchar', 2),
    ('01960000-0001-7008-8001-000000000004'::uuid, 'Parameter @full_name', 'full_name', 22, 'NpgsqlDbType.Varchar', 3),
    ('01960000-0001-7008-8001-000000000005'::uuid, 'Parameter @phone_number', 'phone_number', 22, 'NpgsqlDbType.Varchar', 4),
    ('01960000-0001-7008-8001-000000000006'::uuid, 'Parameter @avatar_url', 'avatar_url', 22, 'NpgsqlDbType.Varchar', 5),
    ('01960000-0001-7008-8001-000000000007'::uuid, 'Parameter @permission', 'permission', 9, 'NpgsqlDbType.Integer', 6),
    ('01960000-0001-7008-8001-000000000008'::uuid, 'Parameter @email', 'email', 22, 'NpgsqlDbType.Varchar', 7),
    ('01960000-0001-7008-8001-000000000009'::uuid, 'Parameter @status', 'status', 9, 'NpgsqlDbType.Integer', 8),
    ('01960000-0001-7008-8001-00000000000a'::uuid, 'Parameter @created_at', 'created_at', 26, 'NpgsqlDbType.TimestampTz', 9),
    ('01960000-0001-7008-8001-00000000000b'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'NpgsqlDbType.TimestampTz', 10)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_insert' AND t.db_type = 8;

-- 2. account_get_by_id (db_type=8, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0002-7008-8000-000000000000'::uuid,
    'account_get_by_id',
    'Get account by primary id',
    NULL,
    $sql$SELECT * FROM public.acc_srv_account WHERE id = @id;$sql$,
    1,
    'AccountService.AuthenService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_id' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0002-7008-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'NpgsqlDbType.Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_id' AND t.db_type = 8;

-- 3. account_get_by_ids (db_type=8, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0003-7008-8000-000000000000'::uuid,
    'account_get_by_ids',
    'Get accounts by list of ids',
    NULL,
    $sql$SELECT e.*
FROM public.acc_srv_account e
JOIN (SELECT unnest(@ids::uuid[]) AS id) c ON e.id = c.id;$sql$,
    1,
    'AccountService.AuthenService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_ids' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0003-7008-8001-000000000001'::uuid, 'Parameter @ids', 'ids', -2147483621, 'NpgsqlDbType.Array|Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_ids' AND t.db_type = 8;

-- 4. account_get_by_username_or_phone_number_or_email (db_type=8, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0004-7008-8000-000000000000'::uuid,
    'account_get_by_username_or_phone_number_or_email',
    'Get accounts matching username, phone_number, or email',
    NULL,
    $sql$SELECT *
FROM public.acc_srv_account
WHERE (LOWER(username) = LOWER(@username)
    OR LOWER(phone_number) = LOWER(@phone_number)
    OR LOWER(email) = LOWER(@email));$sql$,
    1,
    'AccountService.AuthenService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_username_or_phone_number_or_email' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0004-7008-8001-000000000001'::uuid, 'Parameter @username', 'username', 22, 'NpgsqlDbType.Varchar', 0),
    ('01960000-0004-7008-8001-000000000002'::uuid, 'Parameter @phone_number', 'phone_number', 22, 'NpgsqlDbType.Varchar', 1),
    ('01960000-0004-7008-8001-000000000003'::uuid, 'Parameter @email', 'email', 22, 'NpgsqlDbType.Varchar', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_username_or_phone_number_or_email' AND t.db_type = 8;

-- 5. account_get_by_username_and_password (db_type=8, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0005-7008-8000-000000000000'::uuid,
    'account_get_by_username_and_password',
    'Authenticate account by username/phone and password',
    NULL,
    $sql$SELECT *
FROM public.acc_srv_account
WHERE ((LOWER(username) = LOWER(@username)) OR (phone_number = @username))
  AND password = @password;$sql$,
    1,
    'AccountService.AuthenService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_username_and_password' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0005-7008-8001-000000000001'::uuid, 'Parameter @username', 'username', 22, 'NpgsqlDbType.Varchar', 0),
    ('01960000-0005-7008-8001-000000000002'::uuid, 'Parameter @password', 'password', 22, 'NpgsqlDbType.Varchar', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_username_and_password' AND t.db_type = 8;

-- 6. account_update_status (db_type=8, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0006-7008-8000-000000000000'::uuid,
    'account_update_status',
    'Update account status',
    NULL,
    $sql$UPDATE public.acc_srv_account
SET status = @status, updated_at = COALESCE(@updated_at, NOW())
WHERE id = @id;$sql$,
    1,
    'AccountService.AccountService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_update_status' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0006-7008-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'NpgsqlDbType.Uuid', 0),
    ('01960000-0006-7008-8001-000000000002'::uuid, 'Parameter @status', 'status', 9, 'NpgsqlDbType.Integer', 1),
    ('01960000-0006-7008-8001-000000000003'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'NpgsqlDbType.TimestampTz', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_update_status' AND t.db_type = 8;

-- 7. account_update_password (db_type=8, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0007-7008-8000-000000000000'::uuid,
    'account_update_password',
    'Update account password',
    NULL,
    $sql$UPDATE public.acc_srv_account
SET password = @password, updated_at = COALESCE(@updated_at, NOW())
WHERE id = @id;$sql$,
    1,
    'AccountService.AccountService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_update_password' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0007-7008-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'NpgsqlDbType.Uuid', 0),
    ('01960000-0007-7008-8001-000000000002'::uuid, 'Parameter @password', 'password', 22, 'NpgsqlDbType.Varchar', 1),
    ('01960000-0007-7008-8001-000000000003'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'NpgsqlDbType.TimestampTz', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_update_password' AND t.db_type = 8;

-- 8. account_search (db_type=8, access_mode=1)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0008-7008-8000-000000000000'::uuid,
    'account_search',
    'Search active accounts with keyword, permissions, and paging',
    NULL,
    $sql$WITH filtered AS (
    SELECT a.*
    FROM public.acc_srv_account a
    WHERE (@keyword IS NULL OR a.username ILIKE '%' || @keyword || '%' OR a.full_name ILIKE '%' || @keyword || '%')
      AND (@permissions::int[] IS NULL OR EXISTS (SELECT 1 FROM unnest(@permissions::int[]) AS p WHERE (a.permission & p) = p))
      AND a.status <> 0
)
SELECT f.*, t.total_row
FROM filtered f
CROSS JOIN (SELECT COUNT(*) AS total_row FROM filtered) t
ORDER BY f.created_at
LIMIT @page_size OFFSET (@page_index * @page_size);$sql$,
    1,
    'AccountService.AccountService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_search' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0008-7008-8001-000000000001'::uuid, 'Parameter @keyword', 'keyword', 22, 'NpgsqlDbType.Varchar', 0),
    ('01960000-0008-7008-8001-000000000002'::uuid, 'Parameter @permissions', 'permissions', -2147483639, 'NpgsqlDbType.Array|Integer', 1),
    ('01960000-0008-7008-8001-000000000003'::uuid, 'Parameter @page_size', 'page_size', 9, 'NpgsqlDbType.Integer', 2),
    ('01960000-0008-7008-8001-000000000004'::uuid, 'Parameter @page_index', 'page_index', 9, 'NpgsqlDbType.Integer', 3)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_search' AND t.db_type = 8;

-- 9. account_info_upsert (db_type=8, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0009-7008-8000-000000000000'::uuid,
    'account_info_upsert',
    'Upsert account profile info',
    NULL,
    $sql$INSERT INTO public.acc_srv_account_info (id, acc_srv_account_id, full_name, date_of_birth, gender, occupation, marital_status, bio, website, social_links, identification_number, passport_number, tax_code, company_name, company_address, status, current_lang_code, created_at, updated_at)
VALUES (@id, @acc_srv_account_id, @full_name, @date_of_birth, @gender, @occupation, @marital_status, @bio, @website, @social_links, @identification_number, @passport_number, @tax_code, @company_name, @company_address, @status, @current_lang_code, COALESCE(@created_at, NOW()), COALESCE(@updated_at, NOW()))
ON CONFLICT (id) DO UPDATE SET
    full_name = EXCLUDED.full_name,
    date_of_birth = EXCLUDED.date_of_birth,
    gender = EXCLUDED.gender,
    occupation = EXCLUDED.occupation,
    marital_status = EXCLUDED.marital_status,
    bio = EXCLUDED.bio,
    website = EXCLUDED.website,
    social_links = EXCLUDED.social_links,
    identification_number = EXCLUDED.identification_number,
    passport_number = EXCLUDED.passport_number,
    tax_code = EXCLUDED.tax_code,
    company_name = EXCLUDED.company_name,
    company_address = EXCLUDED.company_address,
    status = EXCLUDED.status,
    current_lang_code = EXCLUDED.current_lang_code,
    updated_at = EXCLUDED.updated_at;$sql$,
    1,
    'AccountService.AccountInfoService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_upsert' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0009-7008-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'NpgsqlDbType.Uuid', 0),
    ('01960000-0009-7008-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 27, 'NpgsqlDbType.Uuid', 1),
    ('01960000-0009-7008-8001-000000000003'::uuid, 'Parameter @full_name', 'full_name', 22, 'NpgsqlDbType.Varchar', 2),
    ('01960000-0009-7008-8001-000000000004'::uuid, 'Parameter @date_of_birth', 'date_of_birth', 7, 'NpgsqlDbType.Date', 3),
    ('01960000-0009-7008-8001-000000000005'::uuid, 'Parameter @gender', 'gender', 9, 'NpgsqlDbType.Integer', 4),
    ('01960000-0009-7008-8001-000000000006'::uuid, 'Parameter @occupation', 'occupation', 22, 'NpgsqlDbType.Varchar', 5),
    ('01960000-0009-7008-8001-000000000007'::uuid, 'Parameter @marital_status', 'marital_status', 22, 'NpgsqlDbType.Varchar', 6),
    ('01960000-0009-7008-8001-000000000008'::uuid, 'Parameter @bio', 'bio', 19, 'NpgsqlDbType.Text', 7),
    ('01960000-0009-7008-8001-000000000009'::uuid, 'Parameter @website', 'website', 22, 'NpgsqlDbType.Varchar', 8),
    ('01960000-0009-7008-8001-00000000000a'::uuid, 'Parameter @social_links', 'social_links', 19, 'NpgsqlDbType.Text', 9),
    ('01960000-0009-7008-8001-00000000000b'::uuid, 'Parameter @identification_number', 'identification_number', 22, 'NpgsqlDbType.Varchar', 10),
    ('01960000-0009-7008-8001-00000000000c'::uuid, 'Parameter @passport_number', 'passport_number', 22, 'NpgsqlDbType.Varchar', 11),
    ('01960000-0009-7008-8001-00000000000d'::uuid, 'Parameter @tax_code', 'tax_code', 22, 'NpgsqlDbType.Varchar', 12),
    ('01960000-0009-7008-8001-00000000000e'::uuid, 'Parameter @company_name', 'company_name', 22, 'NpgsqlDbType.Varchar', 13),
    ('01960000-0009-7008-8001-00000000000f'::uuid, 'Parameter @company_address', 'company_address', 22, 'NpgsqlDbType.Varchar', 14),
    ('01960000-0009-7008-8001-000000000010'::uuid, 'Parameter @status', 'status', 9, 'NpgsqlDbType.Integer', 15),
    ('01960000-0009-7008-8001-000000000011'::uuid, 'Parameter @current_lang_code', 'current_lang_code', 22, 'NpgsqlDbType.Varchar', 16),
    ('01960000-0009-7008-8001-000000000012'::uuid, 'Parameter @created_at', 'created_at', 26, 'NpgsqlDbType.TimestampTz', 17),
    ('01960000-0009-7008-8001-000000000013'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'NpgsqlDbType.TimestampTz', 18)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_upsert' AND t.db_type = 8;

-- 10. account_info_active_get_by_id (db_type=8, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000a-7008-8000-000000000000'::uuid,
    'account_info_active_get_by_id',
    'Get active account info by account id',
    NULL,
    $sql$SELECT * FROM public.acc_srv_account_info WHERE acc_srv_account_id = @account_id AND status = 1;$sql$,
    1,
    'AccountService.AuthenService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_active_get_by_id' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000a-7008-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 27, 'NpgsqlDbType.Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_active_get_by_id' AND t.db_type = 8;

-- 11. account_info_active_get_by_ids (db_type=8, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000b-7008-8000-000000000000'::uuid,
    'account_info_active_get_by_ids',
    'Get active account info by account ids',
    NULL,
    $sql$SELECT e.*
FROM public.acc_srv_account_info e
JOIN (SELECT unnest(@account_ids::uuid[]) AS account_id) c ON e.acc_srv_account_id = c.account_id
WHERE e.status = 1;$sql$,
    1,
    'HCare.AccountService.AuthenticationService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_active_get_by_ids' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000b-7008-8001-000000000001'::uuid, 'Parameter @account_ids', 'account_ids', -2147483621, 'NpgsqlDbType.Array|Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_active_get_by_ids' AND t.db_type = 8;

-- 12. account_address_upsert (db_type=8, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000c-7008-8000-000000000000'::uuid,
    'account_address_upsert',
    'Upsert account address',
    NULL,
    $sql$INSERT INTO public.acc_srv_account_address (id, acc_srv_account_id, country_id, province_id, district_id, ward_id, address_line, address_type, province_code, created_at, updated_at)
VALUES (@id, @acc_srv_account_id, @country_id, @province_id, @district_id, @ward_id, @address_line, @address_type, @province_code, COALESCE(@created_at, NOW()), COALESCE(@updated_at, NOW()))
ON CONFLICT (id) DO UPDATE SET
    country_id = EXCLUDED.country_id,
    province_id = EXCLUDED.province_id,
    district_id = EXCLUDED.district_id,
    ward_id = EXCLUDED.ward_id,
    address_line = EXCLUDED.address_line,
    address_type = EXCLUDED.address_type,
    province_code = EXCLUDED.province_code,
    updated_at = EXCLUDED.updated_at;$sql$,
    1,
    'AccountService.AccountInfoService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_address_upsert' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000c-7008-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'NpgsqlDbType.Uuid', 0),
    ('01960000-000c-7008-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 27, 'NpgsqlDbType.Uuid', 1),
    ('01960000-000c-7008-8001-000000000003'::uuid, 'Parameter @country_id', 'country_id', 27, 'NpgsqlDbType.Uuid', 2),
    ('01960000-000c-7008-8001-000000000004'::uuid, 'Parameter @province_id', 'province_id', 27, 'NpgsqlDbType.Uuid', 3),
    ('01960000-000c-7008-8001-000000000005'::uuid, 'Parameter @district_id', 'district_id', 27, 'NpgsqlDbType.Uuid', 4),
    ('01960000-000c-7008-8001-000000000006'::uuid, 'Parameter @ward_id', 'ward_id', 27, 'NpgsqlDbType.Uuid', 5),
    ('01960000-000c-7008-8001-000000000007'::uuid, 'Parameter @address_line', 'address_line', 19, 'NpgsqlDbType.Text', 6),
    ('01960000-000c-7008-8001-000000000008'::uuid, 'Parameter @address_type', 'address_type', 9, 'NpgsqlDbType.Integer', 7),
    ('01960000-000c-7008-8001-000000000009'::uuid, 'Parameter @province_code', 'province_code', 22, 'NpgsqlDbType.Varchar', 8),
    ('01960000-000c-7008-8001-00000000000a'::uuid, 'Parameter @created_at', 'created_at', 26, 'NpgsqlDbType.TimestampTz', 9),
    ('01960000-000c-7008-8001-00000000000b'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'NpgsqlDbType.TimestampTz', 10)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_address_upsert' AND t.db_type = 8;

-- 13. account_addresses_get_by_ids (db_type=8, access_mode=1)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000d-7008-8000-000000000000'::uuid,
    'account_addresses_get_by_ids',
    'Get account addresses by address ids',
    NULL,
    $sql$SELECT e.*
FROM public.acc_srv_account_address e
JOIN (SELECT unnest(@ids::uuid[]) AS id) c ON e.id = c.id;$sql$,
    1,
    'HCare.AccountService.AccountInfoService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_addresses_get_by_ids' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000d-7008-8001-000000000001'::uuid, 'Parameter @ids', 'ids', -2147483621, 'NpgsqlDbType.Array|Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_addresses_get_by_ids' AND t.db_type = 8;

-- 14. account_addresses_default_get_by_account_ids (db_type=8, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000e-7008-8000-000000000000'::uuid,
    'account_addresses_default_get_by_account_ids',
    'Get default addresses by account ids',
    NULL,
    $sql$SELECT e.*
FROM public.acc_srv_account_address e
JOIN (SELECT unnest(@account_ids::uuid[]) AS account_id) c ON e.acc_srv_account_id = c.account_id
WHERE e.address_type = 1;$sql$,
    1,
    'HCare.AccountService.AuthenticationService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_addresses_default_get_by_account_ids' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000e-7008-8001-000000000001'::uuid, 'Parameter @account_ids', 'account_ids', -2147483621, 'NpgsqlDbType.Array|Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_addresses_default_get_by_account_ids' AND t.db_type = 8;

-- 15. account_login_upsert (db_type=8, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000f-7008-8000-000000000000'::uuid,
    'account_login_upsert',
    'Upsert active login session',
    NULL,
    $sql$INSERT INTO public.acc_srv_account_login (id, acc_srv_account_id, username, password, auth_type, login_type, full_name, phone_number, device_id, token, refresh_token, permission, session_id, minute_expire, token_status, avatar_url, email, refresh_token_date, last_sync_date, created_at, updated_at)
VALUES (@id, @acc_srv_account_id, @username, @password, @auth_type, @login_type, @full_name, @phone_number, @device_id, @token, @refresh_token, @permission, @session_id, @minute_expire, @token_status, @avatar_url, @email, @refresh_token_date, COALESCE(@last_sync_date, NOW()), COALESCE(@created_at, NOW()), COALESCE(@updated_at, NOW()))
ON CONFLICT (id) DO UPDATE SET
    token = EXCLUDED.token,
    refresh_token = EXCLUDED.refresh_token,
    permission = EXCLUDED.permission,
    minute_expire = EXCLUDED.minute_expire,
    token_status = EXCLUDED.token_status,
    refresh_token_date = EXCLUDED.refresh_token_date,
    last_sync_date = EXCLUDED.last_sync_date,
    updated_at = EXCLUDED.updated_at;$sql$,
    1,
    'AccountService.AuthenService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_upsert' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000f-7008-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'NpgsqlDbType.Uuid', 0),
    ('01960000-000f-7008-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 27, 'NpgsqlDbType.Uuid', 1),
    ('01960000-000f-7008-8001-000000000003'::uuid, 'Parameter @username', 'username', 22, 'NpgsqlDbType.Varchar', 2),
    ('01960000-000f-7008-8001-000000000004'::uuid, 'Parameter @password', 'password', 22, 'NpgsqlDbType.Varchar', 3),
    ('01960000-000f-7008-8001-000000000005'::uuid, 'Parameter @auth_type', 'auth_type', 9, 'NpgsqlDbType.Integer', 4),
    ('01960000-000f-7008-8001-000000000006'::uuid, 'Parameter @login_type', 'login_type', 9, 'NpgsqlDbType.Integer', 5),
    ('01960000-000f-7008-8001-000000000007'::uuid, 'Parameter @full_name', 'full_name', 22, 'NpgsqlDbType.Varchar', 6),
    ('01960000-000f-7008-8001-000000000008'::uuid, 'Parameter @phone_number', 'phone_number', 22, 'NpgsqlDbType.Varchar', 7),
    ('01960000-000f-7008-8001-000000000009'::uuid, 'Parameter @device_id', 'device_id', 22, 'NpgsqlDbType.Varchar', 8),
    ('01960000-000f-7008-8001-00000000000a'::uuid, 'Parameter @token', 'token', 19, 'NpgsqlDbType.Text', 9),
    ('01960000-000f-7008-8001-00000000000b'::uuid, 'Parameter @refresh_token', 'refresh_token', 19, 'NpgsqlDbType.Text', 10),
    ('01960000-000f-7008-8001-00000000000c'::uuid, 'Parameter @permission', 'permission', 9, 'NpgsqlDbType.Integer', 11),
    ('01960000-000f-7008-8001-00000000000d'::uuid, 'Parameter @session_id', 'session_id', 22, 'NpgsqlDbType.Varchar', 12),
    ('01960000-000f-7008-8001-00000000000e'::uuid, 'Parameter @minute_expire', 'minute_expire', 9, 'NpgsqlDbType.Integer', 13),
    ('01960000-000f-7008-8001-00000000000f'::uuid, 'Parameter @token_status', 'token_status', 9, 'NpgsqlDbType.Integer', 14),
    ('01960000-000f-7008-8001-000000000010'::uuid, 'Parameter @avatar_url', 'avatar_url', 22, 'NpgsqlDbType.Varchar', 15),
    ('01960000-000f-7008-8001-000000000011'::uuid, 'Parameter @email', 'email', 22, 'NpgsqlDbType.Varchar', 16),
    ('01960000-000f-7008-8001-000000000012'::uuid, 'Parameter @refresh_token_date', 'refresh_token_date', 26, 'NpgsqlDbType.TimestampTz', 17),
    ('01960000-000f-7008-8001-000000000013'::uuid, 'Parameter @last_sync_date', 'last_sync_date', 26, 'NpgsqlDbType.TimestampTz', 18),
    ('01960000-000f-7008-8001-000000000014'::uuid, 'Parameter @created_at', 'created_at', 26, 'NpgsqlDbType.TimestampTz', 19),
    ('01960000-000f-7008-8001-000000000015'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'NpgsqlDbType.TimestampTz', 20)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_upsert' AND t.db_type = 8;

-- 16. account_login_info_get_by_session_id (db_type=8, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0010-7008-8000-000000000000'::uuid,
    'account_login_info_get_by_session_id',
    'Get login session by session_id',
    NULL,
    $sql$SELECT * FROM public.acc_srv_account_login WHERE session_id = @session_id;$sql$,
    1,
    'AccountService.AuthenService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_get_by_session_id' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0010-7008-8001-000000000001'::uuid, 'Parameter @session_id', 'session_id', 22, 'NpgsqlDbType.Varchar', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_info_get_by_session_id' AND t.db_type = 8;

-- 17. account_login_info_get_by_refresh_token (db_type=8, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0011-7008-8000-000000000000'::uuid,
    'account_login_info_get_by_refresh_token',
    'Get login session by refresh_token',
    NULL,
    $sql$SELECT * FROM public.acc_srv_account_login WHERE refresh_token = @refresh_token;$sql$,
    1,
    'AccountService.AuthenService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_get_by_refresh_token' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0011-7008-8001-000000000001'::uuid, 'Parameter @refresh_token', 'refresh_token', 19, 'NpgsqlDbType.Text', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_info_get_by_refresh_token' AND t.db_type = 8;

-- 18. account_login_logout_by_session_id (db_type=8, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0012-7008-8000-000000000000'::uuid,
    'account_login_logout_by_session_id',
    'Invalidate login session by session_id',
    NULL,
    $sql$UPDATE public.acc_srv_account_login
SET token_status = 0, updated_at = COALESCE(@updated_at, NOW())
WHERE session_id = @session_id;$sql$,
    1,
    'AccountService.AuthenService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_logout_by_session_id' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0012-7008-8001-000000000001'::uuid, 'Parameter @session_id', 'session_id', 22, 'NpgsqlDbType.Varchar', 0),
    ('01960000-0012-7008-8001-000000000002'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'NpgsqlDbType.TimestampTz', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_logout_by_session_id' AND t.db_type = 8;

-- 19. account_login_hist_insert (db_type=8, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0013-7008-8000-000000000000'::uuid,
    'account_login_hist_insert',
    'Insert login history record',
    NULL,
    $sql$INSERT INTO public.acc_srv_account_login_hist (id, acc_srv_account_id, username, password, auth_type, login_type, full_name, phone_number, device_id, token, refresh_token, permission, session_id, minute_expire, token_status, avatar_url, email, refresh_token_date, last_sync_date, created_at, updated_at)
SELECT @id, @acc_srv_account_id, @username, @password, @auth_type, @login_type, @full_name, @phone_number, @device_id, @token, @refresh_token, @permission, @session_id, @minute_expire, @token_status, @avatar_url, @email, @refresh_token_date, COALESCE(@last_sync_date, NOW()), COALESCE(@created_at, NOW()), COALESCE(@updated_at, NOW())
WHERE NOT EXISTS (SELECT 1 FROM public.acc_srv_account_login_hist h WHERE h.id = @id);$sql$,
    1,
    'AccountService.AuthenService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_hist_insert' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0013-7008-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'NpgsqlDbType.Uuid', 0),
    ('01960000-0013-7008-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 27, 'NpgsqlDbType.Uuid', 1),
    ('01960000-0013-7008-8001-000000000003'::uuid, 'Parameter @username', 'username', 22, 'NpgsqlDbType.Varchar', 2),
    ('01960000-0013-7008-8001-000000000004'::uuid, 'Parameter @password', 'password', 22, 'NpgsqlDbType.Varchar', 3),
    ('01960000-0013-7008-8001-000000000005'::uuid, 'Parameter @auth_type', 'auth_type', 9, 'NpgsqlDbType.Integer', 4),
    ('01960000-0013-7008-8001-000000000006'::uuid, 'Parameter @login_type', 'login_type', 9, 'NpgsqlDbType.Integer', 5),
    ('01960000-0013-7008-8001-000000000007'::uuid, 'Parameter @full_name', 'full_name', 22, 'NpgsqlDbType.Varchar', 6),
    ('01960000-0013-7008-8001-000000000008'::uuid, 'Parameter @phone_number', 'phone_number', 22, 'NpgsqlDbType.Varchar', 7),
    ('01960000-0013-7008-8001-000000000009'::uuid, 'Parameter @device_id', 'device_id', 22, 'NpgsqlDbType.Varchar', 8),
    ('01960000-0013-7008-8001-00000000000a'::uuid, 'Parameter @token', 'token', 19, 'NpgsqlDbType.Text', 9),
    ('01960000-0013-7008-8001-00000000000b'::uuid, 'Parameter @refresh_token', 'refresh_token', 19, 'NpgsqlDbType.Text', 10),
    ('01960000-0013-7008-8001-00000000000c'::uuid, 'Parameter @permission', 'permission', 9, 'NpgsqlDbType.Integer', 11),
    ('01960000-0013-7008-8001-00000000000d'::uuid, 'Parameter @session_id', 'session_id', 22, 'NpgsqlDbType.Varchar', 12),
    ('01960000-0013-7008-8001-00000000000e'::uuid, 'Parameter @minute_expire', 'minute_expire', 9, 'NpgsqlDbType.Integer', 13),
    ('01960000-0013-7008-8001-00000000000f'::uuid, 'Parameter @token_status', 'token_status', 9, 'NpgsqlDbType.Integer', 14),
    ('01960000-0013-7008-8001-000000000010'::uuid, 'Parameter @avatar_url', 'avatar_url', 22, 'NpgsqlDbType.Varchar', 15),
    ('01960000-0013-7008-8001-000000000011'::uuid, 'Parameter @email', 'email', 22, 'NpgsqlDbType.Varchar', 16),
    ('01960000-0013-7008-8001-000000000012'::uuid, 'Parameter @refresh_token_date', 'refresh_token_date', 26, 'NpgsqlDbType.TimestampTz', 17),
    ('01960000-0013-7008-8001-000000000013'::uuid, 'Parameter @last_sync_date', 'last_sync_date', 26, 'NpgsqlDbType.TimestampTz', 18),
    ('01960000-0013-7008-8001-000000000014'::uuid, 'Parameter @created_at', 'created_at', 26, 'NpgsqlDbType.TimestampTz', 19),
    ('01960000-0013-7008-8001-000000000015'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'NpgsqlDbType.TimestampTz', 20)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_hist_insert' AND t.db_type = 8;

-- 20. account_group_upsert (db_type=8, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0014-7008-8000-000000000000'::uuid,
    'account_group_upsert',
    'Upsert account group membership',
    NULL,
    $sql$INSERT INTO public.acc_srv_account_group (id, acc_srv_account_leader_id, acc_srv_account_member, group_name, group_type, created_at, updated_at)
VALUES (@id, @acc_srv_account_leader_id, @acc_srv_account_member, @group_name, @group_type, COALESCE(@created_at, NOW()), COALESCE(@updated_at, NOW()))
ON CONFLICT (id, acc_srv_account_leader_id, acc_srv_account_member) DO UPDATE SET
    group_name = EXCLUDED.group_name,
    group_type = EXCLUDED.group_type,
    updated_at = EXCLUDED.updated_at;$sql$,
    1,
    'AccountService.AccountGroupService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_upsert' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0014-7008-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'NpgsqlDbType.Uuid', 0),
    ('01960000-0014-7008-8001-000000000002'::uuid, 'Parameter @acc_srv_account_leader_id', 'acc_srv_account_leader_id', 27, 'NpgsqlDbType.Uuid', 1),
    ('01960000-0014-7008-8001-000000000003'::uuid, 'Parameter @acc_srv_account_member', 'acc_srv_account_member', 27, 'NpgsqlDbType.Uuid', 2),
    ('01960000-0014-7008-8001-000000000004'::uuid, 'Parameter @group_name', 'group_name', 22, 'NpgsqlDbType.Varchar', 3),
    ('01960000-0014-7008-8001-000000000005'::uuid, 'Parameter @group_type', 'group_type', 9, 'NpgsqlDbType.Integer', 4),
    ('01960000-0014-7008-8001-000000000006'::uuid, 'Parameter @created_at', 'created_at', 26, 'NpgsqlDbType.TimestampTz', 5),
    ('01960000-0014-7008-8001-000000000007'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'NpgsqlDbType.TimestampTz', 6)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_upsert' AND t.db_type = 8;

-- 21. account_group_get_by_group_ids (db_type=8, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0015-7008-8000-000000000000'::uuid,
    'account_group_get_by_group_ids',
    'Get account groups by group_ids with paging',
    NULL,
    $sql$SELECT e.*
FROM public.acc_srv_account_group e
JOIN (SELECT unnest(@group_ids::uuid[]) AS id) c ON e.id = c.id
ORDER BY e.id, e.created_at
LIMIT @page_size OFFSET (@page_index * @page_size);$sql$,
    1,
    'AccountService.AccountGroupService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_get_by_group_ids' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0015-7008-8001-000000000001'::uuid, 'Parameter @group_ids', 'group_ids', -2147483621, 'NpgsqlDbType.Array|Uuid', 0),
    ('01960000-0015-7008-8001-000000000002'::uuid, 'Parameter @page_size', 'page_size', 9, 'NpgsqlDbType.Integer', 1),
    ('01960000-0015-7008-8001-000000000003'::uuid, 'Parameter @page_index', 'page_index', 9, 'NpgsqlDbType.Integer', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_get_by_group_ids' AND t.db_type = 8;

-- 22. account_group_delete_member (db_type=8, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0016-7008-8000-000000000000'::uuid,
    'account_group_delete_member',
    'Delete account group member or group entry',
    NULL,
    $sql$DELETE FROM public.acc_srv_account_group
WHERE id = @id AND acc_srv_account_leader_id = @acc_srv_account_leader_id AND acc_srv_account_member = @acc_srv_account_member;$sql$,
    1,
    'AccountService.AccountGroupService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_delete_member' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0016-7008-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'NpgsqlDbType.Uuid', 0),
    ('01960000-0016-7008-8001-000000000002'::uuid, 'Parameter @acc_srv_account_leader_id', 'acc_srv_account_leader_id', 27, 'NpgsqlDbType.Uuid', 1),
    ('01960000-0016-7008-8001-000000000003'::uuid, 'Parameter @acc_srv_account_member', 'acc_srv_account_member', 27, 'NpgsqlDbType.Uuid', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_delete_member' AND t.db_type = 8;

-- 23. account_permission_controller_upsert (db_type=8, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0017-7008-8000-000000000000'::uuid,
    'account_permission_controller_upsert',
    'Upsert permission controller metadata',
    NULL,
    $sql$INSERT INTO public.acc_srv_account_permission_controller (host_code, version_id, code, permission, description, required_permission, created_at, updated_at)
VALUES (@host_code, @version_id, @code, @permission, @description, @required_permission, COALESCE(@created_at, NOW()), COALESCE(@updated_at, NOW()))
ON CONFLICT (host_code, code) DO UPDATE SET
    version_id = EXCLUDED.version_id,
    permission = EXCLUDED.permission,
    description = EXCLUDED.description,
    required_permission = EXCLUDED.required_permission,
    updated_at = EXCLUDED.updated_at;$sql$,
    1,
    'AccountService.AccountPermissionService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_controller_upsert' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0017-7008-8001-000000000001'::uuid, 'Parameter @host_code', 'host_code', 22, 'NpgsqlDbType.Varchar', 0),
    ('01960000-0017-7008-8001-000000000002'::uuid, 'Parameter @version_id', 'version_id', 27, 'NpgsqlDbType.Uuid', 1),
    ('01960000-0017-7008-8001-000000000003'::uuid, 'Parameter @code', 'code', 22, 'NpgsqlDbType.Varchar', 2),
    ('01960000-0017-7008-8001-000000000004'::uuid, 'Parameter @permission', 'permission', 9, 'NpgsqlDbType.Integer', 3),
    ('01960000-0017-7008-8001-000000000005'::uuid, 'Parameter @description', 'description', 19, 'NpgsqlDbType.Text', 4),
    ('01960000-0017-7008-8001-000000000006'::uuid, 'Parameter @required_permission', 'required_permission', 9, 'NpgsqlDbType.Integer', 5),
    ('01960000-0017-7008-8001-000000000007'::uuid, 'Parameter @created_at', 'created_at', 26, 'NpgsqlDbType.TimestampTz', 6),
    ('01960000-0017-7008-8001-000000000008'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'NpgsqlDbType.TimestampTz', 7)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_controller_upsert' AND t.db_type = 8;

-- 24. account_permission_controller_get_by_codes (db_type=8, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0018-7008-8000-000000000000'::uuid,
    'account_permission_controller_get_by_codes',
    'Get permission controllers by codes',
    NULL,
    $sql$SELECT e.*
FROM public.acc_srv_account_permission_controller e
JOIN (SELECT unnest(@codes::varchar[]) AS code) c ON e.code = c.code;$sql$,
    1,
    'AccountService.AccountPermissionService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_controller_get_by_codes' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0018-7008-8001-000000000001'::uuid, 'Parameter @codes', 'codes', -2147483626, 'NpgsqlDbType.Array|Varchar', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_controller_get_by_codes' AND t.db_type = 8;

-- 25. account_exception_controller_delete_old_version_by_host_code (db_type=8, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0019-7008-8000-000000000000'::uuid,
    'account_exception_controller_delete_old_version_by_host_code',
    'Delete outdated permission controllers for host_code',
    NULL,
    $sql$DELETE FROM public.acc_srv_account_permission_controller
WHERE host_code = @host_code AND version_id <> @version_id;$sql$,
    1,
    'AccountService.AccountPermissionService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_delete_old_version_by_host_code' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0019-7008-8001-000000000001'::uuid, 'Parameter @host_code', 'host_code', 22, 'NpgsqlDbType.Varchar', 0),
    ('01960000-0019-7008-8001-000000000002'::uuid, 'Parameter @version_id', 'version_id', 27, 'NpgsqlDbType.Uuid', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_delete_old_version_by_host_code' AND t.db_type = 8;

-- 26. account_permission_exception_upsert (db_type=8, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001a-7008-8000-000000000000'::uuid,
    'account_permission_exception_upsert',
    'Upsert account permission exception',
    NULL,
    $sql$INSERT INTO public.acc_srv_account_permission_exception (acc_srv_account_id, acc_srv_account_permission_controller_code, access_permission, created_at, updated_at)
VALUES (@acc_srv_account_id, @acc_srv_account_permission_controller_code, @access_permission, COALESCE(@created_at, NOW()), COALESCE(@updated_at, NOW()))
ON CONFLICT (acc_srv_account_id, acc_srv_account_permission_controller_code) DO UPDATE SET
    access_permission = EXCLUDED.access_permission,
    updated_at = EXCLUDED.updated_at;$sql$,
    1,
    'AccountService.AccountPermissionService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_upsert' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001a-7008-8001-000000000001'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 27, 'NpgsqlDbType.Uuid', 0),
    ('01960000-001a-7008-8001-000000000002'::uuid, 'Parameter @acc_srv_account_permission_controller_code', 'acc_srv_account_permission_controller_code', 22, 'NpgsqlDbType.Varchar', 1),
    ('01960000-001a-7008-8001-000000000003'::uuid, 'Parameter @access_permission', 'access_permission', 9, 'NpgsqlDbType.Integer', 2),
    ('01960000-001a-7008-8001-000000000004'::uuid, 'Parameter @created_at', 'created_at', 26, 'NpgsqlDbType.TimestampTz', 3),
    ('01960000-001a-7008-8001-000000000005'::uuid, 'Parameter @updated_at', 'updated_at', 26, 'NpgsqlDbType.TimestampTz', 4)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_exception_upsert' AND t.db_type = 8;

-- 27. account_exception_controller_get_by_account_id (db_type=8, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001b-7008-8000-000000000000'::uuid,
    'account_exception_controller_get_by_account_id',
    'Get permission exceptions by account_id',
    NULL,
    $sql$SELECT * FROM public.acc_srv_account_permission_exception WHERE acc_srv_account_id = @account_id;$sql$,
    1,
    'AccountService.AccountPermissionService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_get_by_account_id' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001b-7008-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 27, 'NpgsqlDbType.Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_get_by_account_id' AND t.db_type = 8;

-- 28. account_exception_controller_get_by_account_id_and_controller_codes (db_type=8, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001c-7008-8000-000000000000'::uuid,
    'account_exception_controller_get_by_account_id_and_controller_codes',
    'Get permission exceptions by account_id and controller_codes',
    NULL,
    $sql$SELECT e.*
FROM public.acc_srv_account_permission_exception e
JOIN (SELECT unnest(@controller_codes::varchar[]) AS code) c ON e.acc_srv_account_permission_controller_code = c.code
WHERE e.acc_srv_account_id = @account_id;$sql$,
    1,
    'AccountService.AccountPermissionService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_get_by_account_id_and_controller_codes' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001c-7008-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 27, 'NpgsqlDbType.Uuid', 0),
    ('01960000-001c-7008-8001-000000000002'::uuid, 'Parameter @controller_codes', 'controller_codes', -2147483626, 'NpgsqlDbType.Array|Varchar', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_get_by_account_id_and_controller_codes' AND t.db_type = 8;

-- 29. account_group_permission_get_list_code_by_group_ids (db_type=8, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001d-7008-8000-000000000000'::uuid,
    'account_group_permission_get_list_code_by_group_ids',
    'Get distinct permission controller codes by group_ids',
    NULL,
    $sql$SELECT DISTINCT ON (acc_srv_account_permission_controller_code) *
FROM public.acc_srv_account_group_permission_controller
WHERE acc_srv_account_group_id = ANY(@group_ids::uuid[])
ORDER BY acc_srv_account_permission_controller_code, created_at DESC;$sql$,
    1,
    'HCare.AccountService.PermissionControllerService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_permission_get_list_code_by_group_ids' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001d-7008-8001-000000000001'::uuid, 'Parameter @group_ids', 'group_ids', -2147483621, 'NpgsqlDbType.Array|Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_permission_get_list_code_by_group_ids' AND t.db_type = 8;

-- 30. account_login_info_to_hist (db_type=8, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001e-7008-8000-000000000000'::uuid,
    'account_login_info_to_hist',
    'Archive expired or logged-out login rows into login_hist',
    NULL,
    $sql$WITH moved AS (
    DELETE FROM public.acc_srv_account_login
    WHERE token_status = 0 OR refresh_token_date < NOW()
    RETURNING *
)
INSERT INTO public.acc_srv_account_login_hist
SELECT * FROM moved;
UPDATE public.acc_srv_account_login SET last_sync_date = NOW();$sql$,
    1,
    'AccountService.AuthenService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_to_hist' AND db_type = 8);

-- 31. account_permission_exception_delete_orphaned (db_type=8, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001f-7008-8000-000000000000'::uuid,
    'account_permission_exception_delete_orphaned',
    'Delete orphaned permission exception rows',
    NULL,
    $sql$DELETE FROM public.acc_srv_account_permission_exception e
WHERE NOT EXISTS (
    SELECT 1 FROM public.acc_srv_account_permission_controller c
    WHERE c.code = e.acc_srv_account_permission_controller_code
);$sql$,
    1,
    'AccountService.AccountPermissionService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_delete_orphaned' AND db_type = 8);

-- 32. account_permission_exception_reconcile (db_type=8, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0020-7008-8000-000000000000'::uuid,
    'account_permission_exception_reconcile',
    'Reconcile redundant permission exceptions matching controller bitmask',
    NULL,
    $sql$DELETE FROM public.acc_srv_account_permission_exception e
USING public.acc_srv_account a, public.acc_srv_account_permission_controller c
WHERE e.acc_srv_account_id = a.id
  AND e.acc_srv_account_permission_controller_code = c.code
  AND c.code = ANY(@controller_codes::varchar[])
  AND (
      (
          (COALESCE(a.permission, 0) & c.permission) <> 0
          AND (c.required_permission IS NULL OR c.required_permission = 0 OR (COALESCE(a.permission, 0) & c.required_permission) <> 0)
          AND e.access_permission = @enable_access
      )
      OR
      (
          (
              (COALESCE(a.permission, 0) & c.permission) = 0
              OR (c.required_permission IS NOT NULL AND c.required_permission <> 0 AND (COALESCE(a.permission, 0) & c.required_permission) = 0)
          )
          AND e.access_permission = @disable_access
      )
  );$sql$,
    1,
    'AccountService.AccountPermissionService',
    8,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_reconcile' AND db_type = 8);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0020-7008-8001-000000000001'::uuid, 'Parameter @controller_codes', 'controller_codes', -2147483626, 'NpgsqlDbType.Array|Varchar', 0),
    ('01960000-0020-7008-8001-000000000002'::uuid, 'Parameter @enable_access', 'enable_access', 9, 'NpgsqlDbType.Integer', 1),
    ('01960000-0020-7008-8001-000000000003'::uuid, 'Parameter @disable_access', 'disable_access', 9, 'NpgsqlDbType.Integer', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_exception_reconcile' AND t.db_type = 8;

COMMIT;

