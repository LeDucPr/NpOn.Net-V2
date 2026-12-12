-- Seed all 32 Account operations for EDb.ClickHouse (9)
BEGIN;

-- 1. account_insert (db_type=9, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0001-7009-8000-000000000000'::uuid,
    'account_insert',
    'Insert new account record',
    NULL,
    $sql$INSERT INTO acc_srv_account (id, username, password, full_name, phone_number, avatar_url, permission, email, status, created_at, updated_at)
VALUES (@id, @username, @password, @full_name, @phone_number, @avatar_url, @permission, @email, @status, @created_at, @updated_at)$sql$,
    1,
    'AccountService.AuthenticationService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_insert' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0001-7009-8001-000000000001'::uuid, 'Parameter @id', 'id', 18, 'EClickHouseDbType.UUID', 0),
    ('01960000-0001-7009-8001-000000000002'::uuid, 'Parameter @username', 'username', 12, 'EClickHouseDbType.String', 1),
    ('01960000-0001-7009-8001-000000000003'::uuid, 'Parameter @password', 'password', 12, 'EClickHouseDbType.String', 2),
    ('01960000-0001-7009-8001-000000000004'::uuid, 'Parameter @full_name', 'full_name', 12, 'EClickHouseDbType.String', 3),
    ('01960000-0001-7009-8001-000000000005'::uuid, 'Parameter @phone_number', 'phone_number', 12, 'EClickHouseDbType.String', 4),
    ('01960000-0001-7009-8001-000000000006'::uuid, 'Parameter @avatar_url', 'avatar_url', 12, 'EClickHouseDbType.String', 5),
    ('01960000-0001-7009-8001-000000000007'::uuid, 'Parameter @permission', 'permission', 3, 'EClickHouseDbType.Int32', 6),
    ('01960000-0001-7009-8001-000000000008'::uuid, 'Parameter @email', 'email', 12, 'EClickHouseDbType.String', 7),
    ('01960000-0001-7009-8001-000000000009'::uuid, 'Parameter @status', 'status', 3, 'EClickHouseDbType.Int32', 8),
    ('01960000-0001-7009-8001-00000000000a'::uuid, 'Parameter @created_at', 'created_at', 17, 'EClickHouseDbType.DateTime64', 9),
    ('01960000-0001-7009-8001-00000000000b'::uuid, 'Parameter @updated_at', 'updated_at', 17, 'EClickHouseDbType.DateTime64', 10)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_insert' AND t.db_type = 9;

-- 2. account_get_by_id (db_type=9, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0002-7009-8000-000000000000'::uuid,
    'account_get_by_id',
    'Get account by primary id',
    NULL,
    $sql$SELECT * FROM acc_srv_account FINAL WHERE id = @id$sql$,
    1,
    'AccountService.AuthenService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_id' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0002-7009-8001-000000000001'::uuid, 'Parameter @id', 'id', 18, 'EClickHouseDbType.UUID', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_id' AND t.db_type = 9;

-- 3. account_get_by_ids (db_type=9, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0003-7009-8000-000000000000'::uuid,
    'account_get_by_ids',
    'Get accounts by list of ids',
    NULL,
    $sql$SELECT * FROM acc_srv_account FINAL WHERE has(splitByChar(',', @ids), toString(id))$sql$,
    1,
    'AccountService.AuthenService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_ids' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0003-7009-8001-000000000001'::uuid, 'Parameter @ids', 'ids', 12, 'EClickHouseDbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_ids' AND t.db_type = 9;

-- 4. account_get_by_username_or_phone_number_or_email (db_type=9, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0004-7009-8000-000000000000'::uuid,
    'account_get_by_username_or_phone_number_or_email',
    'Get accounts matching username, phone_number, or email',
    NULL,
    $sql$SELECT * FROM acc_srv_account FINAL WHERE lower(username) = lower(@username) OR lower(phone_number) = lower(@phone_number) OR lower(email) = lower(@email)$sql$,
    1,
    'AccountService.AuthenService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_username_or_phone_number_or_email' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0004-7009-8001-000000000001'::uuid, 'Parameter @username', 'username', 12, 'EClickHouseDbType.String', 0),
    ('01960000-0004-7009-8001-000000000002'::uuid, 'Parameter @phone_number', 'phone_number', 12, 'EClickHouseDbType.String', 1),
    ('01960000-0004-7009-8001-000000000003'::uuid, 'Parameter @email', 'email', 12, 'EClickHouseDbType.String', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_username_or_phone_number_or_email' AND t.db_type = 9;

-- 5. account_get_by_username_and_password (db_type=9, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0005-7009-8000-000000000000'::uuid,
    'account_get_by_username_and_password',
    'Authenticate account by username/phone and password',
    NULL,
    $sql$SELECT * FROM acc_srv_account FINAL WHERE (lower(username) = lower(@username) OR phone_number = @username) AND password = @password$sql$,
    1,
    'AccountService.AuthenService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_username_and_password' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0005-7009-8001-000000000001'::uuid, 'Parameter @username', 'username', 12, 'EClickHouseDbType.String', 0),
    ('01960000-0005-7009-8001-000000000002'::uuid, 'Parameter @password', 'password', 12, 'EClickHouseDbType.String', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_username_and_password' AND t.db_type = 9;

-- 6. account_update_status (db_type=9, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0006-7009-8000-000000000000'::uuid,
    'account_update_status',
    'Update account status',
    NULL,
    $sql$ALTER TABLE acc_srv_account UPDATE status = @status, updated_at = @updated_at WHERE id = @id SETTINGS mutations_sync = 1$sql$,
    1,
    'AccountService.AccountService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_update_status' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0006-7009-8001-000000000001'::uuid, 'Parameter @id', 'id', 18, 'EClickHouseDbType.UUID', 0),
    ('01960000-0006-7009-8001-000000000002'::uuid, 'Parameter @status', 'status', 3, 'EClickHouseDbType.Int32', 1),
    ('01960000-0006-7009-8001-000000000003'::uuid, 'Parameter @updated_at', 'updated_at', 17, 'EClickHouseDbType.DateTime64', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_update_status' AND t.db_type = 9;

-- 7. account_update_password (db_type=9, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0007-7009-8000-000000000000'::uuid,
    'account_update_password',
    'Update account password',
    NULL,
    $sql$ALTER TABLE acc_srv_account UPDATE password = @password, updated_at = @updated_at WHERE id = @id SETTINGS mutations_sync = 1$sql$,
    1,
    'AccountService.AccountService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_update_password' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0007-7009-8001-000000000001'::uuid, 'Parameter @id', 'id', 18, 'EClickHouseDbType.UUID', 0),
    ('01960000-0007-7009-8001-000000000002'::uuid, 'Parameter @password', 'password', 12, 'EClickHouseDbType.String', 1),
    ('01960000-0007-7009-8001-000000000003'::uuid, 'Parameter @updated_at', 'updated_at', 17, 'EClickHouseDbType.DateTime64', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_update_password' AND t.db_type = 9;

-- 8. account_search (db_type=9, access_mode=1)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0008-7009-8000-000000000000'::uuid,
    'account_search',
    'Search active accounts with keyword, permissions, and paging',
    NULL,
    $sql$SELECT *, count() OVER () AS total_row
FROM acc_srv_account FINAL
WHERE status <> 0
  AND (@keyword IS NULL OR @keyword = '' OR positionCaseInsensitive(username, @keyword) > 0 OR positionCaseInsensitive(full_name, @keyword) > 0)
  AND (@permissions IS NULL OR @permissions = '' OR arrayExists(x -> bitAnd(permission, toInt32OrZero(x)) = toInt32OrZero(x), splitByChar(',', @permissions)))
ORDER BY created_at
LIMIT @page_size OFFSET (@page_index * @page_size)$sql$,
    1,
    'AccountService.AccountService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_search' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0008-7009-8001-000000000001'::uuid, 'Parameter @keyword', 'keyword', 12, 'EClickHouseDbType.String', 0),
    ('01960000-0008-7009-8001-000000000002'::uuid, 'Parameter @permissions', 'permissions', 12, 'EClickHouseDbType.String', 1),
    ('01960000-0008-7009-8001-000000000003'::uuid, 'Parameter @page_size', 'page_size', 3, 'EClickHouseDbType.Int32', 2),
    ('01960000-0008-7009-8001-000000000004'::uuid, 'Parameter @page_index', 'page_index', 3, 'EClickHouseDbType.Int32', 3)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_search' AND t.db_type = 9;

-- 9. account_info_upsert (db_type=9, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0009-7009-8000-000000000000'::uuid,
    'account_info_upsert',
    'Upsert account profile info',
    NULL,
    $sql$INSERT INTO acc_srv_account_info (id, acc_srv_account_id, full_name, date_of_birth, gender, occupation, marital_status, bio, website, social_links, identification_number, passport_number, tax_code, company_name, company_address, status, current_lang_code, created_at, updated_at)
VALUES (@id, @acc_srv_account_id, @full_name, @date_of_birth, @gender, @occupation, @marital_status, @bio, @website, @social_links, @identification_number, @passport_number, @tax_code, @company_name, @company_address, @status, @current_lang_code, @created_at, @updated_at)$sql$,
    1,
    'AccountService.AccountInfoService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_upsert' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0009-7009-8001-000000000001'::uuid, 'Parameter @id', 'id', 18, 'EClickHouseDbType.UUID', 0),
    ('01960000-0009-7009-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 18, 'EClickHouseDbType.UUID', 1),
    ('01960000-0009-7009-8001-000000000003'::uuid, 'Parameter @full_name', 'full_name', 12, 'EClickHouseDbType.String', 2),
    ('01960000-0009-7009-8001-000000000004'::uuid, 'Parameter @date_of_birth', 'date_of_birth', 14, 'EClickHouseDbType.Date', 3),
    ('01960000-0009-7009-8001-000000000005'::uuid, 'Parameter @gender', 'gender', 3, 'EClickHouseDbType.Int32', 4),
    ('01960000-0009-7009-8001-000000000006'::uuid, 'Parameter @occupation', 'occupation', 12, 'EClickHouseDbType.String', 5),
    ('01960000-0009-7009-8001-000000000007'::uuid, 'Parameter @marital_status', 'marital_status', 12, 'EClickHouseDbType.String', 6),
    ('01960000-0009-7009-8001-000000000008'::uuid, 'Parameter @bio', 'bio', 12, 'EClickHouseDbType.String', 7),
    ('01960000-0009-7009-8001-000000000009'::uuid, 'Parameter @website', 'website', 12, 'EClickHouseDbType.String', 8),
    ('01960000-0009-7009-8001-00000000000a'::uuid, 'Parameter @social_links', 'social_links', 12, 'EClickHouseDbType.String', 9),
    ('01960000-0009-7009-8001-00000000000b'::uuid, 'Parameter @identification_number', 'identification_number', 12, 'EClickHouseDbType.String', 10),
    ('01960000-0009-7009-8001-00000000000c'::uuid, 'Parameter @passport_number', 'passport_number', 12, 'EClickHouseDbType.String', 11),
    ('01960000-0009-7009-8001-00000000000d'::uuid, 'Parameter @tax_code', 'tax_code', 12, 'EClickHouseDbType.String', 12),
    ('01960000-0009-7009-8001-00000000000e'::uuid, 'Parameter @company_name', 'company_name', 12, 'EClickHouseDbType.String', 13),
    ('01960000-0009-7009-8001-00000000000f'::uuid, 'Parameter @company_address', 'company_address', 12, 'EClickHouseDbType.String', 14),
    ('01960000-0009-7009-8001-000000000010'::uuid, 'Parameter @status', 'status', 3, 'EClickHouseDbType.Int32', 15),
    ('01960000-0009-7009-8001-000000000011'::uuid, 'Parameter @current_lang_code', 'current_lang_code', 12, 'EClickHouseDbType.String', 16),
    ('01960000-0009-7009-8001-000000000012'::uuid, 'Parameter @created_at', 'created_at', 17, 'EClickHouseDbType.DateTime64', 17),
    ('01960000-0009-7009-8001-000000000013'::uuid, 'Parameter @updated_at', 'updated_at', 17, 'EClickHouseDbType.DateTime64', 18)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_upsert' AND t.db_type = 9;

-- 10. account_info_active_get_by_id (db_type=9, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000a-7009-8000-000000000000'::uuid,
    'account_info_active_get_by_id',
    'Get active account info by account id',
    NULL,
    $sql$SELECT * FROM acc_srv_account_info FINAL WHERE acc_srv_account_id = @account_id AND status = 1$sql$,
    1,
    'AccountService.AuthenService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_active_get_by_id' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000a-7009-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 18, 'EClickHouseDbType.UUID', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_active_get_by_id' AND t.db_type = 9;

-- 11. account_info_active_get_by_ids (db_type=9, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000b-7009-8000-000000000000'::uuid,
    'account_info_active_get_by_ids',
    'Get active account info by account ids',
    NULL,
    $sql$SELECT * FROM acc_srv_account_info FINAL WHERE has(splitByChar(',', @account_ids), toString(acc_srv_account_id)) AND status = 1$sql$,
    1,
    'HCare.AccountService.AuthenticationService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_active_get_by_ids' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000b-7009-8001-000000000001'::uuid, 'Parameter @account_ids', 'account_ids', 12, 'EClickHouseDbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_active_get_by_ids' AND t.db_type = 9;

-- 12. account_address_upsert (db_type=9, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000c-7009-8000-000000000000'::uuid,
    'account_address_upsert',
    'Upsert account address',
    NULL,
    $sql$INSERT INTO acc_srv_account_address (id, acc_srv_account_id, country_id, province_id, district_id, ward_id, address_line, address_type, province_code, created_at, updated_at)
VALUES (@id, @acc_srv_account_id, @country_id, @province_id, @district_id, @ward_id, @address_line, @address_type, @province_code, @created_at, @updated_at)$sql$,
    1,
    'AccountService.AccountInfoService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_address_upsert' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000c-7009-8001-000000000001'::uuid, 'Parameter @id', 'id', 18, 'EClickHouseDbType.UUID', 0),
    ('01960000-000c-7009-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 18, 'EClickHouseDbType.UUID', 1),
    ('01960000-000c-7009-8001-000000000003'::uuid, 'Parameter @country_id', 'country_id', 18, 'EClickHouseDbType.UUID', 2),
    ('01960000-000c-7009-8001-000000000004'::uuid, 'Parameter @province_id', 'province_id', 18, 'EClickHouseDbType.UUID', 3),
    ('01960000-000c-7009-8001-000000000005'::uuid, 'Parameter @district_id', 'district_id', 18, 'EClickHouseDbType.UUID', 4),
    ('01960000-000c-7009-8001-000000000006'::uuid, 'Parameter @ward_id', 'ward_id', 18, 'EClickHouseDbType.UUID', 5),
    ('01960000-000c-7009-8001-000000000007'::uuid, 'Parameter @address_line', 'address_line', 12, 'EClickHouseDbType.String', 6),
    ('01960000-000c-7009-8001-000000000008'::uuid, 'Parameter @address_type', 'address_type', 3, 'EClickHouseDbType.Int32', 7),
    ('01960000-000c-7009-8001-000000000009'::uuid, 'Parameter @province_code', 'province_code', 12, 'EClickHouseDbType.String', 8),
    ('01960000-000c-7009-8001-00000000000a'::uuid, 'Parameter @created_at', 'created_at', 17, 'EClickHouseDbType.DateTime64', 9),
    ('01960000-000c-7009-8001-00000000000b'::uuid, 'Parameter @updated_at', 'updated_at', 17, 'EClickHouseDbType.DateTime64', 10)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_address_upsert' AND t.db_type = 9;

-- 13. account_addresses_get_by_ids (db_type=9, access_mode=1)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000d-7009-8000-000000000000'::uuid,
    'account_addresses_get_by_ids',
    'Get account addresses by address ids',
    NULL,
    $sql$SELECT * FROM acc_srv_account_address FINAL WHERE has(splitByChar(',', @ids), toString(id))$sql$,
    1,
    'HCare.AccountService.AccountInfoService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_addresses_get_by_ids' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000d-7009-8001-000000000001'::uuid, 'Parameter @ids', 'ids', 12, 'EClickHouseDbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_addresses_get_by_ids' AND t.db_type = 9;

-- 14. account_addresses_default_get_by_account_ids (db_type=9, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000e-7009-8000-000000000000'::uuid,
    'account_addresses_default_get_by_account_ids',
    'Get default addresses by account ids',
    NULL,
    $sql$SELECT * FROM acc_srv_account_address FINAL WHERE has(splitByChar(',', @account_ids), toString(acc_srv_account_id)) AND address_type = 1$sql$,
    1,
    'HCare.AccountService.AuthenticationService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_addresses_default_get_by_account_ids' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000e-7009-8001-000000000001'::uuid, 'Parameter @account_ids', 'account_ids', 12, 'EClickHouseDbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_addresses_default_get_by_account_ids' AND t.db_type = 9;

-- 15. account_login_upsert (db_type=9, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000f-7009-8000-000000000000'::uuid,
    'account_login_upsert',
    'Upsert active login session',
    NULL,
    $sql$INSERT INTO acc_srv_account_login (id, acc_srv_account_id, username, password, auth_type, login_type, full_name, phone_number, device_id, token, refresh_token, permission, session_id, minute_expire, token_status, avatar_url, email, refresh_token_date, last_sync_date, created_at, updated_at)
VALUES (@id, @acc_srv_account_id, @username, @password, @auth_type, @login_type, @full_name, @phone_number, @device_id, @token, @refresh_token, @permission, @session_id, @minute_expire, @token_status, @avatar_url, @email, @refresh_token_date, @last_sync_date, @created_at, @updated_at)$sql$,
    1,
    'AccountService.AuthenService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_upsert' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000f-7009-8001-000000000001'::uuid, 'Parameter @id', 'id', 18, 'EClickHouseDbType.UUID', 0),
    ('01960000-000f-7009-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 18, 'EClickHouseDbType.UUID', 1),
    ('01960000-000f-7009-8001-000000000003'::uuid, 'Parameter @username', 'username', 12, 'EClickHouseDbType.String', 2),
    ('01960000-000f-7009-8001-000000000004'::uuid, 'Parameter @password', 'password', 12, 'EClickHouseDbType.String', 3),
    ('01960000-000f-7009-8001-000000000005'::uuid, 'Parameter @auth_type', 'auth_type', 3, 'EClickHouseDbType.Int32', 4),
    ('01960000-000f-7009-8001-000000000006'::uuid, 'Parameter @login_type', 'login_type', 3, 'EClickHouseDbType.Int32', 5),
    ('01960000-000f-7009-8001-000000000007'::uuid, 'Parameter @full_name', 'full_name', 12, 'EClickHouseDbType.String', 6),
    ('01960000-000f-7009-8001-000000000008'::uuid, 'Parameter @phone_number', 'phone_number', 12, 'EClickHouseDbType.String', 7),
    ('01960000-000f-7009-8001-000000000009'::uuid, 'Parameter @device_id', 'device_id', 12, 'EClickHouseDbType.String', 8),
    ('01960000-000f-7009-8001-00000000000a'::uuid, 'Parameter @token', 'token', 12, 'EClickHouseDbType.String', 9),
    ('01960000-000f-7009-8001-00000000000b'::uuid, 'Parameter @refresh_token', 'refresh_token', 12, 'EClickHouseDbType.String', 10),
    ('01960000-000f-7009-8001-00000000000c'::uuid, 'Parameter @permission', 'permission', 3, 'EClickHouseDbType.Int32', 11),
    ('01960000-000f-7009-8001-00000000000d'::uuid, 'Parameter @session_id', 'session_id', 12, 'EClickHouseDbType.String', 12),
    ('01960000-000f-7009-8001-00000000000e'::uuid, 'Parameter @minute_expire', 'minute_expire', 3, 'EClickHouseDbType.Int32', 13),
    ('01960000-000f-7009-8001-00000000000f'::uuid, 'Parameter @token_status', 'token_status', 3, 'EClickHouseDbType.Int32', 14),
    ('01960000-000f-7009-8001-000000000010'::uuid, 'Parameter @avatar_url', 'avatar_url', 12, 'EClickHouseDbType.String', 15),
    ('01960000-000f-7009-8001-000000000011'::uuid, 'Parameter @email', 'email', 12, 'EClickHouseDbType.String', 16),
    ('01960000-000f-7009-8001-000000000012'::uuid, 'Parameter @refresh_token_date', 'refresh_token_date', 17, 'EClickHouseDbType.DateTime64', 17),
    ('01960000-000f-7009-8001-000000000013'::uuid, 'Parameter @last_sync_date', 'last_sync_date', 17, 'EClickHouseDbType.DateTime64', 18),
    ('01960000-000f-7009-8001-000000000014'::uuid, 'Parameter @created_at', 'created_at', 17, 'EClickHouseDbType.DateTime64', 19),
    ('01960000-000f-7009-8001-000000000015'::uuid, 'Parameter @updated_at', 'updated_at', 17, 'EClickHouseDbType.DateTime64', 20)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_upsert' AND t.db_type = 9;

-- 16. account_login_info_get_by_session_id (db_type=9, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0010-7009-8000-000000000000'::uuid,
    'account_login_info_get_by_session_id',
    'Get login session by session_id',
    NULL,
    $sql$SELECT * FROM acc_srv_account_login FINAL WHERE session_id = @session_id$sql$,
    1,
    'AccountService.AuthenService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_get_by_session_id' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0010-7009-8001-000000000001'::uuid, 'Parameter @session_id', 'session_id', 12, 'EClickHouseDbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_info_get_by_session_id' AND t.db_type = 9;

-- 17. account_login_info_get_by_refresh_token (db_type=9, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0011-7009-8000-000000000000'::uuid,
    'account_login_info_get_by_refresh_token',
    'Get login session by refresh_token',
    NULL,
    $sql$SELECT * FROM acc_srv_account_login FINAL WHERE refresh_token = @refresh_token$sql$,
    1,
    'AccountService.AuthenService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_get_by_refresh_token' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0011-7009-8001-000000000001'::uuid, 'Parameter @refresh_token', 'refresh_token', 12, 'EClickHouseDbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_info_get_by_refresh_token' AND t.db_type = 9;

-- 18. account_login_logout_by_session_id (db_type=9, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0012-7009-8000-000000000000'::uuid,
    'account_login_logout_by_session_id',
    'Invalidate login session by session_id',
    NULL,
    $sql$ALTER TABLE acc_srv_account_login UPDATE token_status = 0, updated_at = @updated_at WHERE session_id = @session_id SETTINGS mutations_sync = 1$sql$,
    1,
    'AccountService.AuthenService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_logout_by_session_id' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0012-7009-8001-000000000001'::uuid, 'Parameter @session_id', 'session_id', 12, 'EClickHouseDbType.String', 0),
    ('01960000-0012-7009-8001-000000000002'::uuid, 'Parameter @updated_at', 'updated_at', 17, 'EClickHouseDbType.DateTime64', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_logout_by_session_id' AND t.db_type = 9;

-- 19. account_login_hist_insert (db_type=9, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0013-7009-8000-000000000000'::uuid,
    'account_login_hist_insert',
    'Insert login history record',
    NULL,
    $sql$INSERT INTO acc_srv_account_login_hist (id, acc_srv_account_id, username, password, auth_type, login_type, full_name, phone_number, device_id, token, refresh_token, permission, session_id, minute_expire, token_status, avatar_url, email, refresh_token_date, last_sync_date, created_at, updated_at)
VALUES (@id, @acc_srv_account_id, @username, @password, @auth_type, @login_type, @full_name, @phone_number, @device_id, @token, @refresh_token, @permission, @session_id, @minute_expire, @token_status, @avatar_url, @email, @refresh_token_date, @last_sync_date, @created_at, @updated_at)$sql$,
    1,
    'AccountService.AuthenService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_hist_insert' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0013-7009-8001-000000000001'::uuid, 'Parameter @id', 'id', 18, 'EClickHouseDbType.UUID', 0),
    ('01960000-0013-7009-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 18, 'EClickHouseDbType.UUID', 1),
    ('01960000-0013-7009-8001-000000000003'::uuid, 'Parameter @username', 'username', 12, 'EClickHouseDbType.String', 2),
    ('01960000-0013-7009-8001-000000000004'::uuid, 'Parameter @password', 'password', 12, 'EClickHouseDbType.String', 3),
    ('01960000-0013-7009-8001-000000000005'::uuid, 'Parameter @auth_type', 'auth_type', 3, 'EClickHouseDbType.Int32', 4),
    ('01960000-0013-7009-8001-000000000006'::uuid, 'Parameter @login_type', 'login_type', 3, 'EClickHouseDbType.Int32', 5),
    ('01960000-0013-7009-8001-000000000007'::uuid, 'Parameter @full_name', 'full_name', 12, 'EClickHouseDbType.String', 6),
    ('01960000-0013-7009-8001-000000000008'::uuid, 'Parameter @phone_number', 'phone_number', 12, 'EClickHouseDbType.String', 7),
    ('01960000-0013-7009-8001-000000000009'::uuid, 'Parameter @device_id', 'device_id', 12, 'EClickHouseDbType.String', 8),
    ('01960000-0013-7009-8001-00000000000a'::uuid, 'Parameter @token', 'token', 12, 'EClickHouseDbType.String', 9),
    ('01960000-0013-7009-8001-00000000000b'::uuid, 'Parameter @refresh_token', 'refresh_token', 12, 'EClickHouseDbType.String', 10),
    ('01960000-0013-7009-8001-00000000000c'::uuid, 'Parameter @permission', 'permission', 3, 'EClickHouseDbType.Int32', 11),
    ('01960000-0013-7009-8001-00000000000d'::uuid, 'Parameter @session_id', 'session_id', 12, 'EClickHouseDbType.String', 12),
    ('01960000-0013-7009-8001-00000000000e'::uuid, 'Parameter @minute_expire', 'minute_expire', 3, 'EClickHouseDbType.Int32', 13),
    ('01960000-0013-7009-8001-00000000000f'::uuid, 'Parameter @token_status', 'token_status', 3, 'EClickHouseDbType.Int32', 14),
    ('01960000-0013-7009-8001-000000000010'::uuid, 'Parameter @avatar_url', 'avatar_url', 12, 'EClickHouseDbType.String', 15),
    ('01960000-0013-7009-8001-000000000011'::uuid, 'Parameter @email', 'email', 12, 'EClickHouseDbType.String', 16),
    ('01960000-0013-7009-8001-000000000012'::uuid, 'Parameter @refresh_token_date', 'refresh_token_date', 17, 'EClickHouseDbType.DateTime64', 17),
    ('01960000-0013-7009-8001-000000000013'::uuid, 'Parameter @last_sync_date', 'last_sync_date', 17, 'EClickHouseDbType.DateTime64', 18),
    ('01960000-0013-7009-8001-000000000014'::uuid, 'Parameter @created_at', 'created_at', 17, 'EClickHouseDbType.DateTime64', 19),
    ('01960000-0013-7009-8001-000000000015'::uuid, 'Parameter @updated_at', 'updated_at', 17, 'EClickHouseDbType.DateTime64', 20)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_hist_insert' AND t.db_type = 9;

-- 20. account_group_upsert (db_type=9, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0014-7009-8000-000000000000'::uuid,
    'account_group_upsert',
    'Upsert account group membership',
    NULL,
    $sql$INSERT INTO acc_srv_account_group (id, acc_srv_account_leader_id, acc_srv_account_member, group_name, group_type, created_at, updated_at)
VALUES (@id, @acc_srv_account_leader_id, @acc_srv_account_member, @group_name, @group_type, @created_at, @updated_at)$sql$,
    1,
    'AccountService.AccountGroupService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_upsert' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0014-7009-8001-000000000001'::uuid, 'Parameter @id', 'id', 18, 'EClickHouseDbType.UUID', 0),
    ('01960000-0014-7009-8001-000000000002'::uuid, 'Parameter @acc_srv_account_leader_id', 'acc_srv_account_leader_id', 18, 'EClickHouseDbType.UUID', 1),
    ('01960000-0014-7009-8001-000000000003'::uuid, 'Parameter @acc_srv_account_member', 'acc_srv_account_member', 18, 'EClickHouseDbType.UUID', 2),
    ('01960000-0014-7009-8001-000000000004'::uuid, 'Parameter @group_name', 'group_name', 12, 'EClickHouseDbType.String', 3),
    ('01960000-0014-7009-8001-000000000005'::uuid, 'Parameter @group_type', 'group_type', 3, 'EClickHouseDbType.Int32', 4),
    ('01960000-0014-7009-8001-000000000006'::uuid, 'Parameter @created_at', 'created_at', 17, 'EClickHouseDbType.DateTime64', 5),
    ('01960000-0014-7009-8001-000000000007'::uuid, 'Parameter @updated_at', 'updated_at', 17, 'EClickHouseDbType.DateTime64', 6)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_upsert' AND t.db_type = 9;

-- 21. account_group_get_by_group_ids (db_type=9, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0015-7009-8000-000000000000'::uuid,
    'account_group_get_by_group_ids',
    'Get account groups by group_ids with paging',
    NULL,
    $sql$SELECT * FROM acc_srv_account_group FINAL WHERE has(splitByChar(',', @group_ids), toString(id)) ORDER BY id, created_at LIMIT @page_size OFFSET (@page_index * @page_size)$sql$,
    1,
    'AccountService.AccountGroupService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_get_by_group_ids' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0015-7009-8001-000000000001'::uuid, 'Parameter @group_ids', 'group_ids', 12, 'EClickHouseDbType.String', 0),
    ('01960000-0015-7009-8001-000000000002'::uuid, 'Parameter @page_size', 'page_size', 3, 'EClickHouseDbType.Int32', 1),
    ('01960000-0015-7009-8001-000000000003'::uuid, 'Parameter @page_index', 'page_index', 3, 'EClickHouseDbType.Int32', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_get_by_group_ids' AND t.db_type = 9;

-- 22. account_group_delete_member (db_type=9, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0016-7009-8000-000000000000'::uuid,
    'account_group_delete_member',
    'Delete account group member or group entry',
    NULL,
    $sql$DELETE FROM acc_srv_account_group WHERE id = @id AND acc_srv_account_leader_id = @acc_srv_account_leader_id AND acc_srv_account_member = @acc_srv_account_member SETTINGS mutations_sync = 1$sql$,
    1,
    'AccountService.AccountGroupService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_delete_member' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0016-7009-8001-000000000001'::uuid, 'Parameter @id', 'id', 18, 'EClickHouseDbType.UUID', 0),
    ('01960000-0016-7009-8001-000000000002'::uuid, 'Parameter @acc_srv_account_leader_id', 'acc_srv_account_leader_id', 18, 'EClickHouseDbType.UUID', 1),
    ('01960000-0016-7009-8001-000000000003'::uuid, 'Parameter @acc_srv_account_member', 'acc_srv_account_member', 18, 'EClickHouseDbType.UUID', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_delete_member' AND t.db_type = 9;

-- 23. account_permission_controller_upsert (db_type=9, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0017-7009-8000-000000000000'::uuid,
    'account_permission_controller_upsert',
    'Upsert permission controller metadata',
    NULL,
    $sql$INSERT INTO acc_srv_account_permission_controller (host_code, version_id, code, permission, description, required_permission, created_at, updated_at)
VALUES (@host_code, @version_id, @code, @permission, @description, @required_permission, @created_at, @updated_at)$sql$,
    1,
    'AccountService.AccountPermissionService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_controller_upsert' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0017-7009-8001-000000000001'::uuid, 'Parameter @host_code', 'host_code', 12, 'EClickHouseDbType.String', 0),
    ('01960000-0017-7009-8001-000000000002'::uuid, 'Parameter @version_id', 'version_id', 18, 'EClickHouseDbType.UUID', 1),
    ('01960000-0017-7009-8001-000000000003'::uuid, 'Parameter @code', 'code', 12, 'EClickHouseDbType.String', 2),
    ('01960000-0017-7009-8001-000000000004'::uuid, 'Parameter @permission', 'permission', 3, 'EClickHouseDbType.Int32', 3),
    ('01960000-0017-7009-8001-000000000005'::uuid, 'Parameter @description', 'description', 12, 'EClickHouseDbType.String', 4),
    ('01960000-0017-7009-8001-000000000006'::uuid, 'Parameter @required_permission', 'required_permission', 3, 'EClickHouseDbType.Int32', 5),
    ('01960000-0017-7009-8001-000000000007'::uuid, 'Parameter @created_at', 'created_at', 17, 'EClickHouseDbType.DateTime64', 6),
    ('01960000-0017-7009-8001-000000000008'::uuid, 'Parameter @updated_at', 'updated_at', 17, 'EClickHouseDbType.DateTime64', 7)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_controller_upsert' AND t.db_type = 9;

-- 24. account_permission_controller_get_by_codes (db_type=9, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0018-7009-8000-000000000000'::uuid,
    'account_permission_controller_get_by_codes',
    'Get permission controllers by codes',
    NULL,
    $sql$SELECT * FROM acc_srv_account_permission_controller FINAL WHERE has(splitByChar(',', @codes), code)$sql$,
    1,
    'AccountService.AccountPermissionService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_controller_get_by_codes' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0018-7009-8001-000000000001'::uuid, 'Parameter @codes', 'codes', 12, 'EClickHouseDbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_controller_get_by_codes' AND t.db_type = 9;

-- 25. account_exception_controller_delete_old_version_by_host_code (db_type=9, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0019-7009-8000-000000000000'::uuid,
    'account_exception_controller_delete_old_version_by_host_code',
    'Delete outdated permission controllers for host_code',
    NULL,
    $sql$DELETE FROM acc_srv_account_permission_controller WHERE host_code = @host_code AND version_id != @version_id SETTINGS mutations_sync = 1$sql$,
    1,
    'AccountService.AccountPermissionService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_delete_old_version_by_host_code' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0019-7009-8001-000000000001'::uuid, 'Parameter @host_code', 'host_code', 12, 'EClickHouseDbType.String', 0),
    ('01960000-0019-7009-8001-000000000002'::uuid, 'Parameter @version_id', 'version_id', 18, 'EClickHouseDbType.UUID', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_delete_old_version_by_host_code' AND t.db_type = 9;

-- 26. account_permission_exception_upsert (db_type=9, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001a-7009-8000-000000000000'::uuid,
    'account_permission_exception_upsert',
    'Upsert account permission exception',
    NULL,
    $sql$INSERT INTO acc_srv_account_permission_exception (acc_srv_account_id, acc_srv_account_permission_controller_code, access_permission, created_at, updated_at)
VALUES (@acc_srv_account_id, @acc_srv_account_permission_controller_code, @access_permission, @created_at, @updated_at)$sql$,
    1,
    'AccountService.AccountPermissionService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_upsert' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001a-7009-8001-000000000001'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 18, 'EClickHouseDbType.UUID', 0),
    ('01960000-001a-7009-8001-000000000002'::uuid, 'Parameter @acc_srv_account_permission_controller_code', 'acc_srv_account_permission_controller_code', 12, 'EClickHouseDbType.String', 1),
    ('01960000-001a-7009-8001-000000000003'::uuid, 'Parameter @access_permission', 'access_permission', 3, 'EClickHouseDbType.Int32', 2),
    ('01960000-001a-7009-8001-000000000004'::uuid, 'Parameter @created_at', 'created_at', 17, 'EClickHouseDbType.DateTime64', 3),
    ('01960000-001a-7009-8001-000000000005'::uuid, 'Parameter @updated_at', 'updated_at', 17, 'EClickHouseDbType.DateTime64', 4)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_exception_upsert' AND t.db_type = 9;

-- 27. account_exception_controller_get_by_account_id (db_type=9, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001b-7009-8000-000000000000'::uuid,
    'account_exception_controller_get_by_account_id',
    'Get permission exceptions by account_id',
    NULL,
    $sql$SELECT * FROM acc_srv_account_permission_exception FINAL WHERE acc_srv_account_id = @account_id$sql$,
    1,
    'AccountService.AccountPermissionService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_get_by_account_id' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001b-7009-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 18, 'EClickHouseDbType.UUID', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_get_by_account_id' AND t.db_type = 9;

-- 28. account_exception_controller_get_by_account_id_and_controller_codes (db_type=9, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001c-7009-8000-000000000000'::uuid,
    'account_exception_controller_get_by_account_id_and_controller_codes',
    'Get permission exceptions by account_id and controller_codes',
    NULL,
    $sql$SELECT * FROM acc_srv_account_permission_exception FINAL WHERE acc_srv_account_id = @account_id AND has(splitByChar(',', @controller_codes), acc_srv_account_permission_controller_code)$sql$,
    1,
    'AccountService.AccountPermissionService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_get_by_account_id_and_controller_codes' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001c-7009-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 18, 'EClickHouseDbType.UUID', 0),
    ('01960000-001c-7009-8001-000000000002'::uuid, 'Parameter @controller_codes', 'controller_codes', 12, 'EClickHouseDbType.String', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_get_by_account_id_and_controller_codes' AND t.db_type = 9;

-- 29. account_group_permission_get_list_code_by_group_ids (db_type=9, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001d-7009-8000-000000000000'::uuid,
    'account_group_permission_get_list_code_by_group_ids',
    'Get distinct permission controller codes by group_ids',
    NULL,
    $sql$SELECT * FROM acc_srv_account_group_permission_controller FINAL
WHERE has(splitByChar(',', @group_ids), toString(acc_srv_account_group_id))
ORDER BY created_at DESC
LIMIT 1 BY acc_srv_account_permission_controller_code$sql$,
    1,
    'HCare.AccountService.PermissionControllerService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_permission_get_list_code_by_group_ids' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001d-7009-8001-000000000001'::uuid, 'Parameter @group_ids', 'group_ids', 12, 'EClickHouseDbType.String', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_permission_get_list_code_by_group_ids' AND t.db_type = 9;

-- 30. account_login_info_to_hist (db_type=9, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001e-7009-8000-000000000000'::uuid,
    'account_login_info_to_hist',
    'Archive expired or logged-out login rows into login_hist',
    NULL,
    $sql$INSERT INTO acc_srv_account_login_hist SELECT * FROM acc_srv_account_login FINAL WHERE token_status = 0 OR refresh_token_date < now64(3)$sql$,
    1,
    'AccountService.AuthenService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_to_hist' AND db_type = 9);

-- 31. account_permission_exception_delete_orphaned (db_type=9, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001f-7009-8000-000000000000'::uuid,
    'account_permission_exception_delete_orphaned',
    'Delete orphaned permission exception rows',
    NULL,
    $sql$DELETE FROM acc_srv_account_permission_exception WHERE acc_srv_account_permission_controller_code NOT IN (SELECT code FROM acc_srv_account_permission_controller FINAL) SETTINGS mutations_sync = 1$sql$,
    1,
    'AccountService.AccountPermissionService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_delete_orphaned' AND db_type = 9);

-- 32. account_permission_exception_reconcile (db_type=9, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0020-7009-8000-000000000000'::uuid,
    'account_permission_exception_reconcile',
    'Reconcile redundant permission exceptions matching controller bitmask',
    NULL,
    $sql$DELETE FROM acc_srv_account_permission_exception WHERE has(splitByChar(',', @controller_codes), acc_srv_account_permission_controller_code) AND (access_permission = @enable_access OR access_permission = @disable_access) SETTINGS mutations_sync = 1$sql$,
    1,
    'AccountService.AccountPermissionService',
    9,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_reconcile' AND db_type = 9);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0020-7009-8001-000000000001'::uuid, 'Parameter @controller_codes', 'controller_codes', 12, 'EClickHouseDbType.String', 0),
    ('01960000-0020-7009-8001-000000000002'::uuid, 'Parameter @enable_access', 'enable_access', 3, 'EClickHouseDbType.Int32', 1),
    ('01960000-0020-7009-8001-000000000003'::uuid, 'Parameter @disable_access', 'disable_access', 3, 'EClickHouseDbType.Int32', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_exception_reconcile' AND t.db_type = 9;

COMMIT;

