-- Seed all 32 Account operations for EDb.MySql (10)
BEGIN;

-- 1. account_insert (db_type=10, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0001-700a-8000-000000000000'::uuid,
    'account_insert',
    'Insert new account record',
    NULL,
    $sql$INSERT INTO acc_srv_account (id, username, password, full_name, phone_number, avatar_url, permission, email, status, created_at, updated_at)
VALUES (@id, @username, @password, @full_name, @phone_number, @avatar_url, @permission, @email, @status, COALESCE(@created_at, UTC_TIMESTAMP(6)), COALESCE(@updated_at, UTC_TIMESTAMP(6)))
ON DUPLICATE KEY UPDATE username=VALUES(username), password=VALUES(password), full_name=VALUES(full_name), phone_number=VALUES(phone_number), avatar_url=VALUES(avatar_url), permission=VALUES(permission), email=VALUES(email), status=VALUES(status), updated_at=VALUES(updated_at);$sql$,
    1,
    'AccountService.AuthenticationService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_insert' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0001-700a-8001-000000000001'::uuid, 'Parameter @id', 'id', 253, 'MySqlDbType.VarChar', 0),
    ('01960000-0001-700a-8001-000000000002'::uuid, 'Parameter @username', 'username', 253, 'MySqlDbType.VarChar', 1),
    ('01960000-0001-700a-8001-000000000003'::uuid, 'Parameter @password', 'password', 253, 'MySqlDbType.VarChar', 2),
    ('01960000-0001-700a-8001-000000000004'::uuid, 'Parameter @full_name', 'full_name', 253, 'MySqlDbType.VarChar', 3),
    ('01960000-0001-700a-8001-000000000005'::uuid, 'Parameter @phone_number', 'phone_number', 253, 'MySqlDbType.VarChar', 4),
    ('01960000-0001-700a-8001-000000000006'::uuid, 'Parameter @avatar_url', 'avatar_url', 253, 'MySqlDbType.VarChar', 5),
    ('01960000-0001-700a-8001-000000000007'::uuid, 'Parameter @permission', 'permission', 3, 'MySqlDbType.Int32', 6),
    ('01960000-0001-700a-8001-000000000008'::uuid, 'Parameter @email', 'email', 253, 'MySqlDbType.VarChar', 7),
    ('01960000-0001-700a-8001-000000000009'::uuid, 'Parameter @status', 'status', 3, 'MySqlDbType.Int32', 8),
    ('01960000-0001-700a-8001-00000000000a'::uuid, 'Parameter @created_at', 'created_at', 12, 'MySqlDbType.DateTime', 9),
    ('01960000-0001-700a-8001-00000000000b'::uuid, 'Parameter @updated_at', 'updated_at', 12, 'MySqlDbType.DateTime', 10)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_insert' AND t.db_type = 10;

-- 2. account_get_by_id (db_type=10, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0002-700a-8000-000000000000'::uuid,
    'account_get_by_id',
    'Get account by primary id',
    NULL,
    $sql$SELECT * FROM acc_srv_account WHERE id = @id;$sql$,
    1,
    'AccountService.AuthenService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_id' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0002-700a-8001-000000000001'::uuid, 'Parameter @id', 'id', 253, 'MySqlDbType.VarChar', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_id' AND t.db_type = 10;

-- 3. account_get_by_ids (db_type=10, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0003-700a-8000-000000000000'::uuid,
    'account_get_by_ids',
    'Get accounts by list of ids',
    NULL,
    $sql$SELECT * FROM acc_srv_account WHERE FIND_IN_SET(id, @ids) > 0;$sql$,
    1,
    'AccountService.AuthenService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_ids' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0003-700a-8001-000000000001'::uuid, 'Parameter @ids', 'ids', 253, 'MySqlDbType.VarChar', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_ids' AND t.db_type = 10;

-- 4. account_get_by_username_or_phone_number_or_email (db_type=10, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0004-700a-8000-000000000000'::uuid,
    'account_get_by_username_or_phone_number_or_email',
    'Get accounts matching username, phone_number, or email',
    NULL,
    $sql$SELECT * FROM acc_srv_account WHERE LOWER(username) = LOWER(@username) OR LOWER(phone_number) = LOWER(@phone_number) OR LOWER(email) = LOWER(@email);$sql$,
    1,
    'AccountService.AuthenService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_username_or_phone_number_or_email' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0004-700a-8001-000000000001'::uuid, 'Parameter @username', 'username', 253, 'MySqlDbType.VarChar', 0),
    ('01960000-0004-700a-8001-000000000002'::uuid, 'Parameter @phone_number', 'phone_number', 253, 'MySqlDbType.VarChar', 1),
    ('01960000-0004-700a-8001-000000000003'::uuid, 'Parameter @email', 'email', 253, 'MySqlDbType.VarChar', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_username_or_phone_number_or_email' AND t.db_type = 10;

-- 5. account_get_by_username_and_password (db_type=10, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0005-700a-8000-000000000000'::uuid,
    'account_get_by_username_and_password',
    'Authenticate account by username/phone and password',
    NULL,
    $sql$SELECT * FROM acc_srv_account WHERE (LOWER(username) = LOWER(@username) OR phone_number = @username) AND password = @password;$sql$,
    1,
    'AccountService.AuthenService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_username_and_password' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0005-700a-8001-000000000001'::uuid, 'Parameter @username', 'username', 253, 'MySqlDbType.VarChar', 0),
    ('01960000-0005-700a-8001-000000000002'::uuid, 'Parameter @password', 'password', 253, 'MySqlDbType.VarChar', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_username_and_password' AND t.db_type = 10;

-- 6. account_update_status (db_type=10, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0006-700a-8000-000000000000'::uuid,
    'account_update_status',
    'Update account status',
    NULL,
    $sql$UPDATE acc_srv_account SET status = @status, updated_at = COALESCE(@updated_at, UTC_TIMESTAMP(6)) WHERE id = @id;$sql$,
    1,
    'AccountService.AccountService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_update_status' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0006-700a-8001-000000000001'::uuid, 'Parameter @id', 'id', 253, 'MySqlDbType.VarChar', 0),
    ('01960000-0006-700a-8001-000000000002'::uuid, 'Parameter @status', 'status', 3, 'MySqlDbType.Int32', 1),
    ('01960000-0006-700a-8001-000000000003'::uuid, 'Parameter @updated_at', 'updated_at', 12, 'MySqlDbType.DateTime', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_update_status' AND t.db_type = 10;

-- 7. account_update_password (db_type=10, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0007-700a-8000-000000000000'::uuid,
    'account_update_password',
    'Update account password',
    NULL,
    $sql$UPDATE acc_srv_account SET password = @password, updated_at = COALESCE(@updated_at, UTC_TIMESTAMP(6)) WHERE id = @id;$sql$,
    1,
    'AccountService.AccountService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_update_password' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0007-700a-8001-000000000001'::uuid, 'Parameter @id', 'id', 253, 'MySqlDbType.VarChar', 0),
    ('01960000-0007-700a-8001-000000000002'::uuid, 'Parameter @password', 'password', 253, 'MySqlDbType.VarChar', 1),
    ('01960000-0007-700a-8001-000000000003'::uuid, 'Parameter @updated_at', 'updated_at', 12, 'MySqlDbType.DateTime', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_update_password' AND t.db_type = 10;

-- 8. account_search (db_type=10, access_mode=1)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0008-700a-8000-000000000000'::uuid,
    'account_search',
    'Search active accounts with keyword, permissions, and paging',
    NULL,
    $sql$WITH ranked AS (
    SELECT a.*, COUNT(*) OVER () AS total_row, ROW_NUMBER() OVER (ORDER BY a.created_at) AS rn
    FROM acc_srv_account a
    WHERE (@keyword IS NULL OR a.username LIKE CONCAT('%', @keyword, '%') OR a.full_name LIKE CONCAT('%', @keyword, '%'))
      AND (@permissions IS NULL OR @permissions = '' OR FIND_IN_SET(CAST(a.permission AS CHAR), @permissions) > 0)
      AND a.status <> 0
)
SELECT * FROM ranked WHERE rn > (@page_index * @page_size) AND rn <= ((@page_index + 1) * @page_size);$sql$,
    1,
    'AccountService.AccountService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_search' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0008-700a-8001-000000000001'::uuid, 'Parameter @keyword', 'keyword', 253, 'MySqlDbType.VarChar', 0),
    ('01960000-0008-700a-8001-000000000002'::uuid, 'Parameter @permissions', 'permissions', 253, 'MySqlDbType.VarChar', 1),
    ('01960000-0008-700a-8001-000000000003'::uuid, 'Parameter @page_size', 'page_size', 3, 'MySqlDbType.Int32', 2),
    ('01960000-0008-700a-8001-000000000004'::uuid, 'Parameter @page_index', 'page_index', 3, 'MySqlDbType.Int32', 3)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_search' AND t.db_type = 10;

-- 9. account_info_upsert (db_type=10, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0009-700a-8000-000000000000'::uuid,
    'account_info_upsert',
    'Upsert account profile info',
    NULL,
    $sql$INSERT INTO acc_srv_account_info (id, acc_srv_account_id, full_name, date_of_birth, gender, occupation, marital_status, bio, website, social_links, identification_number, passport_number, tax_code, company_name, company_address, status, current_lang_code, created_at, updated_at)
VALUES (@id, @acc_srv_account_id, @full_name, @date_of_birth, @gender, @occupation, @marital_status, @bio, @website, @social_links, @identification_number, @passport_number, @tax_code, @company_name, @company_address, @status, @current_lang_code, COALESCE(@created_at, UTC_TIMESTAMP(6)), COALESCE(@updated_at, UTC_TIMESTAMP(6)))
ON DUPLICATE KEY UPDATE full_name=VALUES(full_name), date_of_birth=VALUES(date_of_birth), gender=VALUES(gender), occupation=VALUES(occupation), marital_status=VALUES(marital_status), bio=VALUES(bio), website=VALUES(website), social_links=VALUES(social_links), identification_number=VALUES(identification_number), passport_number=VALUES(passport_number), tax_code=VALUES(tax_code), company_name=VALUES(company_name), company_address=VALUES(company_address), status=VALUES(status), current_lang_code=VALUES(current_lang_code), updated_at=VALUES(updated_at);$sql$,
    1,
    'AccountService.AccountInfoService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_upsert' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0009-700a-8001-000000000001'::uuid, 'Parameter @id', 'id', 253, 'MySqlDbType.VarChar', 0),
    ('01960000-0009-700a-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 253, 'MySqlDbType.VarChar', 1),
    ('01960000-0009-700a-8001-000000000003'::uuid, 'Parameter @full_name', 'full_name', 253, 'MySqlDbType.VarChar', 2),
    ('01960000-0009-700a-8001-000000000004'::uuid, 'Parameter @date_of_birth', 'date_of_birth', 10, 'MySqlDbType.Date', 3),
    ('01960000-0009-700a-8001-000000000005'::uuid, 'Parameter @gender', 'gender', 3, 'MySqlDbType.Int32', 4),
    ('01960000-0009-700a-8001-000000000006'::uuid, 'Parameter @occupation', 'occupation', 253, 'MySqlDbType.VarChar', 5),
    ('01960000-0009-700a-8001-000000000007'::uuid, 'Parameter @marital_status', 'marital_status', 253, 'MySqlDbType.VarChar', 6),
    ('01960000-0009-700a-8001-000000000008'::uuid, 'Parameter @bio', 'bio', 752, 'MySqlDbType.Text', 7),
    ('01960000-0009-700a-8001-000000000009'::uuid, 'Parameter @website', 'website', 253, 'MySqlDbType.VarChar', 8),
    ('01960000-0009-700a-8001-00000000000a'::uuid, 'Parameter @social_links', 'social_links', 752, 'MySqlDbType.Text', 9),
    ('01960000-0009-700a-8001-00000000000b'::uuid, 'Parameter @identification_number', 'identification_number', 253, 'MySqlDbType.VarChar', 10),
    ('01960000-0009-700a-8001-00000000000c'::uuid, 'Parameter @passport_number', 'passport_number', 253, 'MySqlDbType.VarChar', 11),
    ('01960000-0009-700a-8001-00000000000d'::uuid, 'Parameter @tax_code', 'tax_code', 253, 'MySqlDbType.VarChar', 12),
    ('01960000-0009-700a-8001-00000000000e'::uuid, 'Parameter @company_name', 'company_name', 253, 'MySqlDbType.VarChar', 13),
    ('01960000-0009-700a-8001-00000000000f'::uuid, 'Parameter @company_address', 'company_address', 253, 'MySqlDbType.VarChar', 14),
    ('01960000-0009-700a-8001-000000000010'::uuid, 'Parameter @status', 'status', 3, 'MySqlDbType.Int32', 15),
    ('01960000-0009-700a-8001-000000000011'::uuid, 'Parameter @current_lang_code', 'current_lang_code', 253, 'MySqlDbType.VarChar', 16),
    ('01960000-0009-700a-8001-000000000012'::uuid, 'Parameter @created_at', 'created_at', 12, 'MySqlDbType.DateTime', 17),
    ('01960000-0009-700a-8001-000000000013'::uuid, 'Parameter @updated_at', 'updated_at', 12, 'MySqlDbType.DateTime', 18)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_upsert' AND t.db_type = 10;

-- 10. account_info_active_get_by_id (db_type=10, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000a-700a-8000-000000000000'::uuid,
    'account_info_active_get_by_id',
    'Get active account info by account id',
    NULL,
    $sql$SELECT * FROM acc_srv_account_info WHERE acc_srv_account_id = @account_id AND status = 1;$sql$,
    1,
    'AccountService.AuthenService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_active_get_by_id' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000a-700a-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 253, 'MySqlDbType.VarChar', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_active_get_by_id' AND t.db_type = 10;

-- 11. account_info_active_get_by_ids (db_type=10, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000b-700a-8000-000000000000'::uuid,
    'account_info_active_get_by_ids',
    'Get active account info by account ids',
    NULL,
    $sql$SELECT * FROM acc_srv_account_info WHERE FIND_IN_SET(acc_srv_account_id, @account_ids) > 0 AND status = 1;$sql$,
    1,
    'HCare.AccountService.AuthenticationService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_active_get_by_ids' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000b-700a-8001-000000000001'::uuid, 'Parameter @account_ids', 'account_ids', 253, 'MySqlDbType.VarChar', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_active_get_by_ids' AND t.db_type = 10;

-- 12. account_address_upsert (db_type=10, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000c-700a-8000-000000000000'::uuid,
    'account_address_upsert',
    'Upsert account address',
    NULL,
    $sql$INSERT INTO acc_srv_account_address (id, acc_srv_account_id, country_id, province_id, district_id, ward_id, address_line, address_type, province_code, created_at, updated_at)
VALUES (@id, @acc_srv_account_id, @country_id, @province_id, @district_id, @ward_id, @address_line, @address_type, @province_code, COALESCE(@created_at, UTC_TIMESTAMP(6)), COALESCE(@updated_at, UTC_TIMESTAMP(6)))
ON DUPLICATE KEY UPDATE country_id=VALUES(country_id), province_id=VALUES(province_id), district_id=VALUES(district_id), ward_id=VALUES(ward_id), address_line=VALUES(address_line), address_type=VALUES(address_type), province_code=VALUES(province_code), updated_at=VALUES(updated_at);$sql$,
    1,
    'AccountService.AccountInfoService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_address_upsert' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000c-700a-8001-000000000001'::uuid, 'Parameter @id', 'id', 253, 'MySqlDbType.VarChar', 0),
    ('01960000-000c-700a-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 253, 'MySqlDbType.VarChar', 1),
    ('01960000-000c-700a-8001-000000000003'::uuid, 'Parameter @country_id', 'country_id', 253, 'MySqlDbType.VarChar', 2),
    ('01960000-000c-700a-8001-000000000004'::uuid, 'Parameter @province_id', 'province_id', 253, 'MySqlDbType.VarChar', 3),
    ('01960000-000c-700a-8001-000000000005'::uuid, 'Parameter @district_id', 'district_id', 253, 'MySqlDbType.VarChar', 4),
    ('01960000-000c-700a-8001-000000000006'::uuid, 'Parameter @ward_id', 'ward_id', 253, 'MySqlDbType.VarChar', 5),
    ('01960000-000c-700a-8001-000000000007'::uuid, 'Parameter @address_line', 'address_line', 752, 'MySqlDbType.Text', 6),
    ('01960000-000c-700a-8001-000000000008'::uuid, 'Parameter @address_type', 'address_type', 3, 'MySqlDbType.Int32', 7),
    ('01960000-000c-700a-8001-000000000009'::uuid, 'Parameter @province_code', 'province_code', 253, 'MySqlDbType.VarChar', 8),
    ('01960000-000c-700a-8001-00000000000a'::uuid, 'Parameter @created_at', 'created_at', 12, 'MySqlDbType.DateTime', 9),
    ('01960000-000c-700a-8001-00000000000b'::uuid, 'Parameter @updated_at', 'updated_at', 12, 'MySqlDbType.DateTime', 10)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_address_upsert' AND t.db_type = 10;

-- 13. account_addresses_get_by_ids (db_type=10, access_mode=1)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000d-700a-8000-000000000000'::uuid,
    'account_addresses_get_by_ids',
    'Get account addresses by address ids',
    NULL,
    $sql$SELECT * FROM acc_srv_account_address WHERE FIND_IN_SET(id, @ids) > 0;$sql$,
    1,
    'HCare.AccountService.AccountInfoService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_addresses_get_by_ids' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000d-700a-8001-000000000001'::uuid, 'Parameter @ids', 'ids', 253, 'MySqlDbType.VarChar', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_addresses_get_by_ids' AND t.db_type = 10;

-- 14. account_addresses_default_get_by_account_ids (db_type=10, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000e-700a-8000-000000000000'::uuid,
    'account_addresses_default_get_by_account_ids',
    'Get default addresses by account ids',
    NULL,
    $sql$SELECT * FROM acc_srv_account_address WHERE FIND_IN_SET(acc_srv_account_id, @account_ids) > 0 AND address_type = 1;$sql$,
    1,
    'HCare.AccountService.AuthenticationService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_addresses_default_get_by_account_ids' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000e-700a-8001-000000000001'::uuid, 'Parameter @account_ids', 'account_ids', 253, 'MySqlDbType.VarChar', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_addresses_default_get_by_account_ids' AND t.db_type = 10;

-- 15. account_login_upsert (db_type=10, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000f-700a-8000-000000000000'::uuid,
    'account_login_upsert',
    'Upsert active login session',
    NULL,
    $sql$INSERT INTO acc_srv_account_login (id, acc_srv_account_id, username, password, auth_type, login_type, full_name, phone_number, device_id, token, refresh_token, permission, session_id, minute_expire, token_status, avatar_url, email, refresh_token_date, last_sync_date, created_at, updated_at)
VALUES (@id, @acc_srv_account_id, @username, @password, @auth_type, @login_type, @full_name, @phone_number, @device_id, @token, @refresh_token, @permission, @session_id, @minute_expire, @token_status, @avatar_url, @email, @refresh_token_date, COALESCE(@last_sync_date, UTC_TIMESTAMP(6)), COALESCE(@created_at, UTC_TIMESTAMP(6)), COALESCE(@updated_at, UTC_TIMESTAMP(6)))
ON DUPLICATE KEY UPDATE token=VALUES(token), refresh_token=VALUES(refresh_token), permission=VALUES(permission), minute_expire=VALUES(minute_expire), token_status=VALUES(token_status), refresh_token_date=VALUES(refresh_token_date), last_sync_date=VALUES(last_sync_date), updated_at=VALUES(updated_at);$sql$,
    1,
    'AccountService.AuthenService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_upsert' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000f-700a-8001-000000000001'::uuid, 'Parameter @id', 'id', 253, 'MySqlDbType.VarChar', 0),
    ('01960000-000f-700a-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 253, 'MySqlDbType.VarChar', 1),
    ('01960000-000f-700a-8001-000000000003'::uuid, 'Parameter @username', 'username', 253, 'MySqlDbType.VarChar', 2),
    ('01960000-000f-700a-8001-000000000004'::uuid, 'Parameter @password', 'password', 253, 'MySqlDbType.VarChar', 3),
    ('01960000-000f-700a-8001-000000000005'::uuid, 'Parameter @auth_type', 'auth_type', 3, 'MySqlDbType.Int32', 4),
    ('01960000-000f-700a-8001-000000000006'::uuid, 'Parameter @login_type', 'login_type', 3, 'MySqlDbType.Int32', 5),
    ('01960000-000f-700a-8001-000000000007'::uuid, 'Parameter @full_name', 'full_name', 253, 'MySqlDbType.VarChar', 6),
    ('01960000-000f-700a-8001-000000000008'::uuid, 'Parameter @phone_number', 'phone_number', 253, 'MySqlDbType.VarChar', 7),
    ('01960000-000f-700a-8001-000000000009'::uuid, 'Parameter @device_id', 'device_id', 253, 'MySqlDbType.VarChar', 8),
    ('01960000-000f-700a-8001-00000000000a'::uuid, 'Parameter @token', 'token', 752, 'MySqlDbType.Text', 9),
    ('01960000-000f-700a-8001-00000000000b'::uuid, 'Parameter @refresh_token', 'refresh_token', 752, 'MySqlDbType.Text', 10),
    ('01960000-000f-700a-8001-00000000000c'::uuid, 'Parameter @permission', 'permission', 3, 'MySqlDbType.Int32', 11),
    ('01960000-000f-700a-8001-00000000000d'::uuid, 'Parameter @session_id', 'session_id', 253, 'MySqlDbType.VarChar', 12),
    ('01960000-000f-700a-8001-00000000000e'::uuid, 'Parameter @minute_expire', 'minute_expire', 3, 'MySqlDbType.Int32', 13),
    ('01960000-000f-700a-8001-00000000000f'::uuid, 'Parameter @token_status', 'token_status', 3, 'MySqlDbType.Int32', 14),
    ('01960000-000f-700a-8001-000000000010'::uuid, 'Parameter @avatar_url', 'avatar_url', 253, 'MySqlDbType.VarChar', 15),
    ('01960000-000f-700a-8001-000000000011'::uuid, 'Parameter @email', 'email', 253, 'MySqlDbType.VarChar', 16),
    ('01960000-000f-700a-8001-000000000012'::uuid, 'Parameter @refresh_token_date', 'refresh_token_date', 12, 'MySqlDbType.DateTime', 17),
    ('01960000-000f-700a-8001-000000000013'::uuid, 'Parameter @last_sync_date', 'last_sync_date', 12, 'MySqlDbType.DateTime', 18),
    ('01960000-000f-700a-8001-000000000014'::uuid, 'Parameter @created_at', 'created_at', 12, 'MySqlDbType.DateTime', 19),
    ('01960000-000f-700a-8001-000000000015'::uuid, 'Parameter @updated_at', 'updated_at', 12, 'MySqlDbType.DateTime', 20)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_upsert' AND t.db_type = 10;

-- 16. account_login_info_get_by_session_id (db_type=10, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0010-700a-8000-000000000000'::uuid,
    'account_login_info_get_by_session_id',
    'Get login session by session_id',
    NULL,
    $sql$SELECT * FROM acc_srv_account_login WHERE session_id = @session_id;$sql$,
    1,
    'AccountService.AuthenService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_get_by_session_id' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0010-700a-8001-000000000001'::uuid, 'Parameter @session_id', 'session_id', 253, 'MySqlDbType.VarChar', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_info_get_by_session_id' AND t.db_type = 10;

-- 17. account_login_info_get_by_refresh_token (db_type=10, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0011-700a-8000-000000000000'::uuid,
    'account_login_info_get_by_refresh_token',
    'Get login session by refresh_token',
    NULL,
    $sql$SELECT * FROM acc_srv_account_login WHERE refresh_token = @refresh_token;$sql$,
    1,
    'AccountService.AuthenService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_get_by_refresh_token' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0011-700a-8001-000000000001'::uuid, 'Parameter @refresh_token', 'refresh_token', 752, 'MySqlDbType.Text', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_info_get_by_refresh_token' AND t.db_type = 10;

-- 18. account_login_logout_by_session_id (db_type=10, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0012-700a-8000-000000000000'::uuid,
    'account_login_logout_by_session_id',
    'Invalidate login session by session_id',
    NULL,
    $sql$UPDATE acc_srv_account_login SET token_status = 0, updated_at = COALESCE(@updated_at, UTC_TIMESTAMP(6)) WHERE session_id = @session_id;$sql$,
    1,
    'AccountService.AuthenService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_logout_by_session_id' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0012-700a-8001-000000000001'::uuid, 'Parameter @session_id', 'session_id', 253, 'MySqlDbType.VarChar', 0),
    ('01960000-0012-700a-8001-000000000002'::uuid, 'Parameter @updated_at', 'updated_at', 12, 'MySqlDbType.DateTime', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_logout_by_session_id' AND t.db_type = 10;

-- 19. account_login_hist_insert (db_type=10, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0013-700a-8000-000000000000'::uuid,
    'account_login_hist_insert',
    'Insert login history record',
    NULL,
    $sql$INSERT IGNORE INTO acc_srv_account_login_hist (id, acc_srv_account_id, username, password, auth_type, login_type, full_name, phone_number, device_id, token, refresh_token, permission, session_id, minute_expire, token_status, avatar_url, email, refresh_token_date, last_sync_date, created_at, updated_at)
VALUES (@id, @acc_srv_account_id, @username, @password, @auth_type, @login_type, @full_name, @phone_number, @device_id, @token, @refresh_token, @permission, @session_id, @minute_expire, @token_status, @avatar_url, @email, @refresh_token_date, COALESCE(@last_sync_date, UTC_TIMESTAMP(6)), COALESCE(@created_at, UTC_TIMESTAMP(6)), COALESCE(@updated_at, UTC_TIMESTAMP(6)));$sql$,
    1,
    'AccountService.AuthenService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_hist_insert' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0013-700a-8001-000000000001'::uuid, 'Parameter @id', 'id', 253, 'MySqlDbType.VarChar', 0),
    ('01960000-0013-700a-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 253, 'MySqlDbType.VarChar', 1),
    ('01960000-0013-700a-8001-000000000003'::uuid, 'Parameter @username', 'username', 253, 'MySqlDbType.VarChar', 2),
    ('01960000-0013-700a-8001-000000000004'::uuid, 'Parameter @password', 'password', 253, 'MySqlDbType.VarChar', 3),
    ('01960000-0013-700a-8001-000000000005'::uuid, 'Parameter @auth_type', 'auth_type', 3, 'MySqlDbType.Int32', 4),
    ('01960000-0013-700a-8001-000000000006'::uuid, 'Parameter @login_type', 'login_type', 3, 'MySqlDbType.Int32', 5),
    ('01960000-0013-700a-8001-000000000007'::uuid, 'Parameter @full_name', 'full_name', 253, 'MySqlDbType.VarChar', 6),
    ('01960000-0013-700a-8001-000000000008'::uuid, 'Parameter @phone_number', 'phone_number', 253, 'MySqlDbType.VarChar', 7),
    ('01960000-0013-700a-8001-000000000009'::uuid, 'Parameter @device_id', 'device_id', 253, 'MySqlDbType.VarChar', 8),
    ('01960000-0013-700a-8001-00000000000a'::uuid, 'Parameter @token', 'token', 752, 'MySqlDbType.Text', 9),
    ('01960000-0013-700a-8001-00000000000b'::uuid, 'Parameter @refresh_token', 'refresh_token', 752, 'MySqlDbType.Text', 10),
    ('01960000-0013-700a-8001-00000000000c'::uuid, 'Parameter @permission', 'permission', 3, 'MySqlDbType.Int32', 11),
    ('01960000-0013-700a-8001-00000000000d'::uuid, 'Parameter @session_id', 'session_id', 253, 'MySqlDbType.VarChar', 12),
    ('01960000-0013-700a-8001-00000000000e'::uuid, 'Parameter @minute_expire', 'minute_expire', 3, 'MySqlDbType.Int32', 13),
    ('01960000-0013-700a-8001-00000000000f'::uuid, 'Parameter @token_status', 'token_status', 3, 'MySqlDbType.Int32', 14),
    ('01960000-0013-700a-8001-000000000010'::uuid, 'Parameter @avatar_url', 'avatar_url', 253, 'MySqlDbType.VarChar', 15),
    ('01960000-0013-700a-8001-000000000011'::uuid, 'Parameter @email', 'email', 253, 'MySqlDbType.VarChar', 16),
    ('01960000-0013-700a-8001-000000000012'::uuid, 'Parameter @refresh_token_date', 'refresh_token_date', 12, 'MySqlDbType.DateTime', 17),
    ('01960000-0013-700a-8001-000000000013'::uuid, 'Parameter @last_sync_date', 'last_sync_date', 12, 'MySqlDbType.DateTime', 18),
    ('01960000-0013-700a-8001-000000000014'::uuid, 'Parameter @created_at', 'created_at', 12, 'MySqlDbType.DateTime', 19),
    ('01960000-0013-700a-8001-000000000015'::uuid, 'Parameter @updated_at', 'updated_at', 12, 'MySqlDbType.DateTime', 20)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_hist_insert' AND t.db_type = 10;

-- 20. account_group_upsert (db_type=10, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0014-700a-8000-000000000000'::uuid,
    'account_group_upsert',
    'Upsert account group membership',
    NULL,
    $sql$INSERT INTO acc_srv_account_group (id, acc_srv_account_leader_id, acc_srv_account_member, group_name, group_type, created_at, updated_at)
VALUES (@id, @acc_srv_account_leader_id, @acc_srv_account_member, @group_name, @group_type, COALESCE(@created_at, UTC_TIMESTAMP(6)), COALESCE(@updated_at, UTC_TIMESTAMP(6)))
ON DUPLICATE KEY UPDATE group_name=VALUES(group_name), group_type=VALUES(group_type), updated_at=VALUES(updated_at);$sql$,
    1,
    'AccountService.AccountGroupService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_upsert' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0014-700a-8001-000000000001'::uuid, 'Parameter @id', 'id', 253, 'MySqlDbType.VarChar', 0),
    ('01960000-0014-700a-8001-000000000002'::uuid, 'Parameter @acc_srv_account_leader_id', 'acc_srv_account_leader_id', 253, 'MySqlDbType.VarChar', 1),
    ('01960000-0014-700a-8001-000000000003'::uuid, 'Parameter @acc_srv_account_member', 'acc_srv_account_member', 253, 'MySqlDbType.VarChar', 2),
    ('01960000-0014-700a-8001-000000000004'::uuid, 'Parameter @group_name', 'group_name', 253, 'MySqlDbType.VarChar', 3),
    ('01960000-0014-700a-8001-000000000005'::uuid, 'Parameter @group_type', 'group_type', 3, 'MySqlDbType.Int32', 4),
    ('01960000-0014-700a-8001-000000000006'::uuid, 'Parameter @created_at', 'created_at', 12, 'MySqlDbType.DateTime', 5),
    ('01960000-0014-700a-8001-000000000007'::uuid, 'Parameter @updated_at', 'updated_at', 12, 'MySqlDbType.DateTime', 6)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_upsert' AND t.db_type = 10;

-- 21. account_group_get_by_group_ids (db_type=10, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0015-700a-8000-000000000000'::uuid,
    'account_group_get_by_group_ids',
    'Get account groups by group_ids with paging',
    NULL,
    $sql$WITH ranked AS (
    SELECT e.*, ROW_NUMBER() OVER (ORDER BY e.id, e.created_at) AS rn
    FROM acc_srv_account_group e
    WHERE FIND_IN_SET(e.id, @group_ids) > 0
)
SELECT * FROM ranked WHERE rn > (@page_index * @page_size) AND rn <= ((@page_index + 1) * @page_size);$sql$,
    1,
    'AccountService.AccountGroupService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_get_by_group_ids' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0015-700a-8001-000000000001'::uuid, 'Parameter @group_ids', 'group_ids', 253, 'MySqlDbType.VarChar', 0),
    ('01960000-0015-700a-8001-000000000002'::uuid, 'Parameter @page_size', 'page_size', 3, 'MySqlDbType.Int32', 1),
    ('01960000-0015-700a-8001-000000000003'::uuid, 'Parameter @page_index', 'page_index', 3, 'MySqlDbType.Int32', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_get_by_group_ids' AND t.db_type = 10;

-- 22. account_group_delete_member (db_type=10, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0016-700a-8000-000000000000'::uuid,
    'account_group_delete_member',
    'Delete account group member or group entry',
    NULL,
    $sql$DELETE FROM acc_srv_account_group WHERE id = @id AND acc_srv_account_leader_id = @acc_srv_account_leader_id AND acc_srv_account_member = @acc_srv_account_member;$sql$,
    1,
    'AccountService.AccountGroupService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_delete_member' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0016-700a-8001-000000000001'::uuid, 'Parameter @id', 'id', 253, 'MySqlDbType.VarChar', 0),
    ('01960000-0016-700a-8001-000000000002'::uuid, 'Parameter @acc_srv_account_leader_id', 'acc_srv_account_leader_id', 253, 'MySqlDbType.VarChar', 1),
    ('01960000-0016-700a-8001-000000000003'::uuid, 'Parameter @acc_srv_account_member', 'acc_srv_account_member', 253, 'MySqlDbType.VarChar', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_delete_member' AND t.db_type = 10;

-- 23. account_permission_controller_upsert (db_type=10, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0017-700a-8000-000000000000'::uuid,
    'account_permission_controller_upsert',
    'Upsert permission controller metadata',
    NULL,
    $sql$INSERT INTO acc_srv_account_permission_controller (host_code, version_id, code, permission, description, required_permission, created_at, updated_at)
VALUES (@host_code, @version_id, @code, @permission, @description, @required_permission, COALESCE(@created_at, UTC_TIMESTAMP(6)), COALESCE(@updated_at, UTC_TIMESTAMP(6)))
ON DUPLICATE KEY UPDATE version_id=VALUES(version_id), permission=VALUES(permission), description=VALUES(description), required_permission=VALUES(required_permission), updated_at=VALUES(updated_at);$sql$,
    1,
    'AccountService.AccountPermissionService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_controller_upsert' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0017-700a-8001-000000000001'::uuid, 'Parameter @host_code', 'host_code', 253, 'MySqlDbType.VarChar', 0),
    ('01960000-0017-700a-8001-000000000002'::uuid, 'Parameter @version_id', 'version_id', 253, 'MySqlDbType.VarChar', 1),
    ('01960000-0017-700a-8001-000000000003'::uuid, 'Parameter @code', 'code', 253, 'MySqlDbType.VarChar', 2),
    ('01960000-0017-700a-8001-000000000004'::uuid, 'Parameter @permission', 'permission', 3, 'MySqlDbType.Int32', 3),
    ('01960000-0017-700a-8001-000000000005'::uuid, 'Parameter @description', 'description', 752, 'MySqlDbType.Text', 4),
    ('01960000-0017-700a-8001-000000000006'::uuid, 'Parameter @required_permission', 'required_permission', 3, 'MySqlDbType.Int32', 5),
    ('01960000-0017-700a-8001-000000000007'::uuid, 'Parameter @created_at', 'created_at', 12, 'MySqlDbType.DateTime', 6),
    ('01960000-0017-700a-8001-000000000008'::uuid, 'Parameter @updated_at', 'updated_at', 12, 'MySqlDbType.DateTime', 7)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_controller_upsert' AND t.db_type = 10;

-- 24. account_permission_controller_get_by_codes (db_type=10, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0018-700a-8000-000000000000'::uuid,
    'account_permission_controller_get_by_codes',
    'Get permission controllers by codes',
    NULL,
    $sql$SELECT * FROM acc_srv_account_permission_controller WHERE FIND_IN_SET(code, @codes) > 0;$sql$,
    1,
    'AccountService.AccountPermissionService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_controller_get_by_codes' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0018-700a-8001-000000000001'::uuid, 'Parameter @codes', 'codes', 253, 'MySqlDbType.VarChar', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_controller_get_by_codes' AND t.db_type = 10;

-- 25. account_exception_controller_delete_old_version_by_host_code (db_type=10, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0019-700a-8000-000000000000'::uuid,
    'account_exception_controller_delete_old_version_by_host_code',
    'Delete outdated permission controllers for host_code',
    NULL,
    $sql$DELETE FROM acc_srv_account_permission_controller WHERE host_code = @host_code AND version_id <> @version_id;$sql$,
    1,
    'AccountService.AccountPermissionService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_delete_old_version_by_host_code' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0019-700a-8001-000000000001'::uuid, 'Parameter @host_code', 'host_code', 253, 'MySqlDbType.VarChar', 0),
    ('01960000-0019-700a-8001-000000000002'::uuid, 'Parameter @version_id', 'version_id', 253, 'MySqlDbType.VarChar', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_delete_old_version_by_host_code' AND t.db_type = 10;

-- 26. account_permission_exception_upsert (db_type=10, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001a-700a-8000-000000000000'::uuid,
    'account_permission_exception_upsert',
    'Upsert account permission exception',
    NULL,
    $sql$INSERT INTO acc_srv_account_permission_exception (acc_srv_account_id, acc_srv_account_permission_controller_code, access_permission, created_at, updated_at)
VALUES (@acc_srv_account_id, @acc_srv_account_permission_controller_code, @access_permission, COALESCE(@created_at, UTC_TIMESTAMP(6)), COALESCE(@updated_at, UTC_TIMESTAMP(6)))
ON DUPLICATE KEY UPDATE access_permission=VALUES(access_permission), updated_at=VALUES(updated_at);$sql$,
    1,
    'AccountService.AccountPermissionService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_upsert' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001a-700a-8001-000000000001'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 253, 'MySqlDbType.VarChar', 0),
    ('01960000-001a-700a-8001-000000000002'::uuid, 'Parameter @acc_srv_account_permission_controller_code', 'acc_srv_account_permission_controller_code', 253, 'MySqlDbType.VarChar', 1),
    ('01960000-001a-700a-8001-000000000003'::uuid, 'Parameter @access_permission', 'access_permission', 3, 'MySqlDbType.Int32', 2),
    ('01960000-001a-700a-8001-000000000004'::uuid, 'Parameter @created_at', 'created_at', 12, 'MySqlDbType.DateTime', 3),
    ('01960000-001a-700a-8001-000000000005'::uuid, 'Parameter @updated_at', 'updated_at', 12, 'MySqlDbType.DateTime', 4)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_exception_upsert' AND t.db_type = 10;

-- 27. account_exception_controller_get_by_account_id (db_type=10, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001b-700a-8000-000000000000'::uuid,
    'account_exception_controller_get_by_account_id',
    'Get permission exceptions by account_id',
    NULL,
    $sql$SELECT * FROM acc_srv_account_permission_exception WHERE acc_srv_account_id = @account_id;$sql$,
    1,
    'AccountService.AccountPermissionService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_get_by_account_id' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001b-700a-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 253, 'MySqlDbType.VarChar', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_get_by_account_id' AND t.db_type = 10;

-- 28. account_exception_controller_get_by_account_id_and_controller_codes (db_type=10, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001c-700a-8000-000000000000'::uuid,
    'account_exception_controller_get_by_account_id_and_controller_codes',
    'Get permission exceptions by account_id and controller_codes',
    NULL,
    $sql$SELECT * FROM acc_srv_account_permission_exception WHERE acc_srv_account_id = @account_id AND FIND_IN_SET(acc_srv_account_permission_controller_code, @controller_codes) > 0;$sql$,
    1,
    'AccountService.AccountPermissionService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_get_by_account_id_and_controller_codes' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001c-700a-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 253, 'MySqlDbType.VarChar', 0),
    ('01960000-001c-700a-8001-000000000002'::uuid, 'Parameter @controller_codes', 'controller_codes', 253, 'MySqlDbType.VarChar', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_get_by_account_id_and_controller_codes' AND t.db_type = 10;

-- 29. account_group_permission_get_list_code_by_group_ids (db_type=10, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001d-700a-8000-000000000000'::uuid,
    'account_group_permission_get_list_code_by_group_ids',
    'Get distinct permission controller codes by group_ids',
    NULL,
    $sql$SELECT * FROM (
    SELECT e.*, ROW_NUMBER() OVER (PARTITION BY e.acc_srv_account_permission_controller_code ORDER BY e.created_at DESC) AS rn
    FROM acc_srv_account_group_permission_controller e
    WHERE FIND_IN_SET(e.acc_srv_account_group_id, @group_ids) > 0
) ranked WHERE rn = 1;$sql$,
    1,
    'HCare.AccountService.PermissionControllerService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_permission_get_list_code_by_group_ids' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001d-700a-8001-000000000001'::uuid, 'Parameter @group_ids', 'group_ids', 253, 'MySqlDbType.VarChar', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_permission_get_list_code_by_group_ids' AND t.db_type = 10;

-- 30. account_login_info_to_hist (db_type=10, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001e-700a-8000-000000000000'::uuid,
    'account_login_info_to_hist',
    'Archive expired or logged-out login rows into login_hist',
    NULL,
    $sql$INSERT IGNORE INTO acc_srv_account_login_hist SELECT * FROM acc_srv_account_login WHERE token_status = 0 OR refresh_token_date < UTC_TIMESTAMP(6);
DELETE FROM acc_srv_account_login WHERE token_status = 0 OR refresh_token_date < UTC_TIMESTAMP(6);
UPDATE acc_srv_account_login SET last_sync_date = UTC_TIMESTAMP(6);$sql$,
    1,
    'AccountService.AuthenService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_to_hist' AND db_type = 10);

-- 31. account_permission_exception_delete_orphaned (db_type=10, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001f-700a-8000-000000000000'::uuid,
    'account_permission_exception_delete_orphaned',
    'Delete orphaned permission exception rows',
    NULL,
    $sql$DELETE e FROM acc_srv_account_permission_exception e
LEFT JOIN acc_srv_account_permission_controller c ON c.code = e.acc_srv_account_permission_controller_code
WHERE c.code IS NULL;$sql$,
    1,
    'AccountService.AccountPermissionService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_delete_orphaned' AND db_type = 10);

-- 32. account_permission_exception_reconcile (db_type=10, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0020-700a-8000-000000000000'::uuid,
    'account_permission_exception_reconcile',
    'Reconcile redundant permission exceptions matching controller bitmask',
    NULL,
    $sql$DELETE e FROM acc_srv_account_permission_exception e
INNER JOIN acc_srv_account a ON e.acc_srv_account_id = a.id
INNER JOIN acc_srv_account_permission_controller c ON e.acc_srv_account_permission_controller_code = c.code
WHERE FIND_IN_SET(c.code, @controller_codes) > 0
  AND (
      ((COALESCE(a.permission, 0) & c.permission) <> 0 AND (c.required_permission IS NULL OR c.required_permission = 0 OR (COALESCE(a.permission, 0) & c.required_permission) <> 0) AND e.access_permission = @enable_access)
      OR
      (((COALESCE(a.permission, 0) & c.permission) = 0 OR (c.required_permission IS NOT NULL AND c.required_permission <> 0 AND (COALESCE(a.permission, 0) & c.required_permission) = 0)) AND e.access_permission = @disable_access)
  );$sql$,
    1,
    'AccountService.AccountPermissionService',
    10,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_reconcile' AND db_type = 10);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0020-700a-8001-000000000001'::uuid, 'Parameter @controller_codes', 'controller_codes', 253, 'MySqlDbType.VarChar', 0),
    ('01960000-0020-700a-8001-000000000002'::uuid, 'Parameter @enable_access', 'enable_access', 3, 'MySqlDbType.Int32', 1),
    ('01960000-0020-700a-8001-000000000003'::uuid, 'Parameter @disable_access', 'disable_access', 3, 'MySqlDbType.Int32', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_exception_reconcile' AND t.db_type = 10;

COMMIT;

