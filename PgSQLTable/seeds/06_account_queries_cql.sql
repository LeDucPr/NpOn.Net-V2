-- Seed all 32 Account operations for EDb.Cassandra (1) and EDb.ScyllaDb (2)
BEGIN;

-- 1. account_insert (db_type=1, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0001-7001-8000-000000000000'::uuid,
    'account_insert',
    'Insert new account record',
    NULL,
    $sql$INSERT INTO acc_srv_account (id, username, password, full_name, phone_number, avatar_url, permission, email, status, created_at, updated_at) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)$sql$,
    1,
    'AccountService.AuthenticationService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_insert' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0001-7001-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'ECassandraDbType.Uuid', 0),
    ('01960000-0001-7001-8001-000000000002'::uuid, 'Parameter @username', 'username', 19, 'ECassandraDbType.Text', 1),
    ('01960000-0001-7001-8001-000000000003'::uuid, 'Parameter @password', 'password', 19, 'ECassandraDbType.Text', 2),
    ('01960000-0001-7001-8001-000000000004'::uuid, 'Parameter @full_name', 'full_name', 19, 'ECassandraDbType.Text', 3),
    ('01960000-0001-7001-8001-000000000005'::uuid, 'Parameter @phone_number', 'phone_number', 19, 'ECassandraDbType.Text', 4),
    ('01960000-0001-7001-8001-000000000006'::uuid, 'Parameter @avatar_url', 'avatar_url', 19, 'ECassandraDbType.Text', 5),
    ('01960000-0001-7001-8001-000000000007'::uuid, 'Parameter @permission', 'permission', 9, 'ECassandraDbType.Int', 6),
    ('01960000-0001-7001-8001-000000000008'::uuid, 'Parameter @email', 'email', 19, 'ECassandraDbType.Text', 7),
    ('01960000-0001-7001-8001-000000000009'::uuid, 'Parameter @status', 'status', 9, 'ECassandraDbType.Int', 8),
    ('01960000-0001-7001-8001-00000000000a'::uuid, 'Parameter @created_at', 'created_at', 21, 'ECassandraDbType.Timestamp', 9),
    ('01960000-0001-7001-8001-00000000000b'::uuid, 'Parameter @updated_at', 'updated_at', 21, 'ECassandraDbType.Timestamp', 10)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_insert' AND t.db_type = 1;

-- 2. account_get_by_id (db_type=1, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0002-7001-8000-000000000000'::uuid,
    'account_get_by_id',
    'Get account by primary id',
    NULL,
    $sql$SELECT id, username, password, full_name, phone_number, avatar_url, permission, email, status, created_at, updated_at FROM acc_srv_account WHERE id = ?$sql$,
    1,
    'AccountService.AuthenService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_id' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0002-7001-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'ECassandraDbType.Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_id' AND t.db_type = 1;

-- 3. account_get_by_ids (db_type=1, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0003-7001-8000-000000000000'::uuid,
    'account_get_by_ids',
    'Get accounts by list of ids',
    NULL,
    $sql$SELECT id, username, password, full_name, phone_number, avatar_url, permission, email, status, created_at, updated_at FROM acc_srv_account WHERE id IN ?$sql$,
    1,
    'AccountService.AuthenService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_ids' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0003-7001-8001-000000000001'::uuid, 'Parameter @ids', 'ids', -2147483621, 'ECassandraDbType.List|Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_ids' AND t.db_type = 1;

-- 4. account_get_by_username_or_phone_number_or_email (db_type=1, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0004-7001-8000-000000000000'::uuid,
    'account_get_by_username_or_phone_number_or_email',
    'Get accounts matching username, phone_number, or email',
    NULL,
    $sql$SELECT id, username, password, full_name, phone_number, avatar_url, permission, email, status, created_at, updated_at FROM acc_srv_account WHERE username = ? ALLOW FILTERING$sql$,
    1,
    'AccountService.AuthenService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_username_or_phone_number_or_email' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0004-7001-8001-000000000001'::uuid, 'Parameter @username', 'username', 19, 'ECassandraDbType.Text', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_username_or_phone_number_or_email' AND t.db_type = 1;

-- 5. account_get_by_username_and_password (db_type=1, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0005-7001-8000-000000000000'::uuid,
    'account_get_by_username_and_password',
    'Authenticate account by username/phone and password',
    NULL,
    $sql$SELECT id, username, password, full_name, phone_number, avatar_url, permission, email, status, created_at, updated_at FROM acc_srv_account WHERE username = ? AND password = ? ALLOW FILTERING$sql$,
    1,
    'AccountService.AuthenService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_username_and_password' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0005-7001-8001-000000000001'::uuid, 'Parameter @username', 'username', 19, 'ECassandraDbType.Text', 0),
    ('01960000-0005-7001-8001-000000000002'::uuid, 'Parameter @password', 'password', 19, 'ECassandraDbType.Text', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_username_and_password' AND t.db_type = 1;

-- 6. account_update_status (db_type=1, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0006-7001-8000-000000000000'::uuid,
    'account_update_status',
    'Update account status',
    NULL,
    $sql$UPDATE acc_srv_account SET status = ?, updated_at = ? WHERE id = ?$sql$,
    1,
    'AccountService.AccountService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_update_status' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0006-7001-8001-000000000001'::uuid, 'Parameter @status', 'status', 9, 'ECassandraDbType.Int', 0),
    ('01960000-0006-7001-8001-000000000002'::uuid, 'Parameter @updated_at', 'updated_at', 21, 'ECassandraDbType.Timestamp', 1),
    ('01960000-0006-7001-8001-000000000003'::uuid, 'Parameter @id', 'id', 27, 'ECassandraDbType.Uuid', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_update_status' AND t.db_type = 1;

-- 7. account_update_password (db_type=1, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0007-7001-8000-000000000000'::uuid,
    'account_update_password',
    'Update account password',
    NULL,
    $sql$UPDATE acc_srv_account SET password = ?, updated_at = ? WHERE id = ?$sql$,
    1,
    'AccountService.AccountService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_update_password' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0007-7001-8001-000000000001'::uuid, 'Parameter @password', 'password', 19, 'ECassandraDbType.Text', 0),
    ('01960000-0007-7001-8001-000000000002'::uuid, 'Parameter @updated_at', 'updated_at', 21, 'ECassandraDbType.Timestamp', 1),
    ('01960000-0007-7001-8001-000000000003'::uuid, 'Parameter @id', 'id', 27, 'ECassandraDbType.Uuid', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_update_password' AND t.db_type = 1;

-- 8. account_search (db_type=1, access_mode=1)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0008-7001-8000-000000000000'::uuid,
    'account_search',
    'Search active accounts with keyword, permissions, and paging',
    NULL,
    $sql$SELECT id, username, password, full_name, phone_number, avatar_url, permission, email, status, created_at, updated_at FROM acc_srv_account LIMIT ?$sql$,
    1,
    'AccountService.AccountService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_search' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0008-7001-8001-000000000001'::uuid, 'Parameter @page_size', 'page_size', 9, 'ECassandraDbType.Int', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_search' AND t.db_type = 1;

-- 9. account_info_upsert (db_type=1, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0009-7001-8000-000000000000'::uuid,
    'account_info_upsert',
    'Upsert account profile info',
    NULL,
    $sql$INSERT INTO acc_srv_account_info (id, acc_srv_account_id, full_name, date_of_birth, gender, occupation, marital_status, bio, website, social_links, identification_number, passport_number, tax_code, company_name, company_address, status, current_lang_code, created_at, updated_at) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)$sql$,
    1,
    'AccountService.AccountInfoService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_upsert' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0009-7001-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'ECassandraDbType.Uuid', 0),
    ('01960000-0009-7001-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 27, 'ECassandraDbType.Uuid', 1),
    ('01960000-0009-7001-8001-000000000003'::uuid, 'Parameter @full_name', 'full_name', 19, 'ECassandraDbType.Text', 2),
    ('01960000-0009-7001-8001-000000000004'::uuid, 'Parameter @date_of_birth', 'date_of_birth', 7, 'ECassandraDbType.Date', 3),
    ('01960000-0009-7001-8001-000000000005'::uuid, 'Parameter @gender', 'gender', 9, 'ECassandraDbType.Int', 4),
    ('01960000-0009-7001-8001-000000000006'::uuid, 'Parameter @occupation', 'occupation', 19, 'ECassandraDbType.Text', 5),
    ('01960000-0009-7001-8001-000000000007'::uuid, 'Parameter @marital_status', 'marital_status', 19, 'ECassandraDbType.Text', 6),
    ('01960000-0009-7001-8001-000000000008'::uuid, 'Parameter @bio', 'bio', 19, 'ECassandraDbType.Text', 7),
    ('01960000-0009-7001-8001-000000000009'::uuid, 'Parameter @website', 'website', 19, 'ECassandraDbType.Text', 8),
    ('01960000-0009-7001-8001-00000000000a'::uuid, 'Parameter @social_links', 'social_links', 19, 'ECassandraDbType.Text', 9),
    ('01960000-0009-7001-8001-00000000000b'::uuid, 'Parameter @identification_number', 'identification_number', 19, 'ECassandraDbType.Text', 10),
    ('01960000-0009-7001-8001-00000000000c'::uuid, 'Parameter @passport_number', 'passport_number', 19, 'ECassandraDbType.Text', 11),
    ('01960000-0009-7001-8001-00000000000d'::uuid, 'Parameter @tax_code', 'tax_code', 19, 'ECassandraDbType.Text', 12),
    ('01960000-0009-7001-8001-00000000000e'::uuid, 'Parameter @company_name', 'company_name', 19, 'ECassandraDbType.Text', 13),
    ('01960000-0009-7001-8001-00000000000f'::uuid, 'Parameter @company_address', 'company_address', 19, 'ECassandraDbType.Text', 14),
    ('01960000-0009-7001-8001-000000000010'::uuid, 'Parameter @status', 'status', 9, 'ECassandraDbType.Int', 15),
    ('01960000-0009-7001-8001-000000000011'::uuid, 'Parameter @current_lang_code', 'current_lang_code', 19, 'ECassandraDbType.Text', 16),
    ('01960000-0009-7001-8001-000000000012'::uuid, 'Parameter @created_at', 'created_at', 21, 'ECassandraDbType.Timestamp', 17),
    ('01960000-0009-7001-8001-000000000013'::uuid, 'Parameter @updated_at', 'updated_at', 21, 'ECassandraDbType.Timestamp', 18)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_upsert' AND t.db_type = 1;

-- 10. account_info_active_get_by_id (db_type=1, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000a-7001-8000-000000000000'::uuid,
    'account_info_active_get_by_id',
    'Get active account info by account id',
    NULL,
    $sql$SELECT id, acc_srv_account_id, full_name, date_of_birth, gender, occupation, marital_status, bio, website, social_links, identification_number, passport_number, tax_code, company_name, company_address, status, current_lang_code, created_at, updated_at FROM acc_srv_account_info WHERE acc_srv_account_id = ? AND status = 1 ALLOW FILTERING$sql$,
    1,
    'AccountService.AuthenService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_active_get_by_id' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000a-7001-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 27, 'ECassandraDbType.Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_active_get_by_id' AND t.db_type = 1;

-- 11. account_info_active_get_by_ids (db_type=1, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000b-7001-8000-000000000000'::uuid,
    'account_info_active_get_by_ids',
    'Get active account info by account ids',
    NULL,
    $sql$SELECT id, acc_srv_account_id, full_name, date_of_birth, gender, occupation, marital_status, bio, website, social_links, identification_number, passport_number, tax_code, company_name, company_address, status, current_lang_code, created_at, updated_at FROM acc_srv_account_info WHERE acc_srv_account_id IN ? AND status = 1 ALLOW FILTERING$sql$,
    1,
    'HCare.AccountService.AuthenticationService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_active_get_by_ids' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000b-7001-8001-000000000001'::uuid, 'Parameter @account_ids', 'account_ids', -2147483621, 'ECassandraDbType.List|Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_active_get_by_ids' AND t.db_type = 1;

-- 12. account_address_upsert (db_type=1, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000c-7001-8000-000000000000'::uuid,
    'account_address_upsert',
    'Upsert account address',
    NULL,
    $sql$INSERT INTO acc_srv_account_address (id, acc_srv_account_id, country_id, province_id, district_id, ward_id, address_line, address_type, province_code, created_at, updated_at) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)$sql$,
    1,
    'AccountService.AccountInfoService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_address_upsert' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000c-7001-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'ECassandraDbType.Uuid', 0),
    ('01960000-000c-7001-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 27, 'ECassandraDbType.Uuid', 1),
    ('01960000-000c-7001-8001-000000000003'::uuid, 'Parameter @country_id', 'country_id', 27, 'ECassandraDbType.Uuid', 2),
    ('01960000-000c-7001-8001-000000000004'::uuid, 'Parameter @province_id', 'province_id', 27, 'ECassandraDbType.Uuid', 3),
    ('01960000-000c-7001-8001-000000000005'::uuid, 'Parameter @district_id', 'district_id', 27, 'ECassandraDbType.Uuid', 4),
    ('01960000-000c-7001-8001-000000000006'::uuid, 'Parameter @ward_id', 'ward_id', 27, 'ECassandraDbType.Uuid', 5),
    ('01960000-000c-7001-8001-000000000007'::uuid, 'Parameter @address_line', 'address_line', 19, 'ECassandraDbType.Text', 6),
    ('01960000-000c-7001-8001-000000000008'::uuid, 'Parameter @address_type', 'address_type', 9, 'ECassandraDbType.Int', 7),
    ('01960000-000c-7001-8001-000000000009'::uuid, 'Parameter @province_code', 'province_code', 19, 'ECassandraDbType.Text', 8),
    ('01960000-000c-7001-8001-00000000000a'::uuid, 'Parameter @created_at', 'created_at', 21, 'ECassandraDbType.Timestamp', 9),
    ('01960000-000c-7001-8001-00000000000b'::uuid, 'Parameter @updated_at', 'updated_at', 21, 'ECassandraDbType.Timestamp', 10)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_address_upsert' AND t.db_type = 1;

-- 13. account_addresses_get_by_ids (db_type=1, access_mode=1)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000d-7001-8000-000000000000'::uuid,
    'account_addresses_get_by_ids',
    'Get account addresses by address ids',
    NULL,
    $sql$SELECT id, acc_srv_account_id, country_id, province_id, district_id, ward_id, address_line, address_type, province_code, created_at, updated_at FROM acc_srv_account_address WHERE id IN ?$sql$,
    1,
    'HCare.AccountService.AccountInfoService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_addresses_get_by_ids' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000d-7001-8001-000000000001'::uuid, 'Parameter @ids', 'ids', -2147483621, 'ECassandraDbType.List|Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_addresses_get_by_ids' AND t.db_type = 1;

-- 14. account_addresses_default_get_by_account_ids (db_type=1, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000e-7001-8000-000000000000'::uuid,
    'account_addresses_default_get_by_account_ids',
    'Get default addresses by account ids',
    NULL,
    $sql$SELECT id, acc_srv_account_id, country_id, province_id, district_id, ward_id, address_line, address_type, province_code, created_at, updated_at FROM acc_srv_account_address WHERE acc_srv_account_id IN ? AND address_type = 1 ALLOW FILTERING$sql$,
    1,
    'HCare.AccountService.AuthenticationService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_addresses_default_get_by_account_ids' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000e-7001-8001-000000000001'::uuid, 'Parameter @account_ids', 'account_ids', -2147483621, 'ECassandraDbType.List|Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_addresses_default_get_by_account_ids' AND t.db_type = 1;

-- 15. account_login_upsert (db_type=1, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000f-7001-8000-000000000000'::uuid,
    'account_login_upsert',
    'Upsert active login session',
    NULL,
    $sql$INSERT INTO acc_srv_account_login (id, acc_srv_account_id, username, password, auth_type, login_type, full_name, phone_number, device_id, "token", refresh_token, permission, session_id, minute_expire, token_status, avatar_url, email, refresh_token_date, last_sync_date, created_at, updated_at) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)$sql$,
    1,
    'AccountService.AuthenService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_upsert' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000f-7001-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'ECassandraDbType.Uuid', 0),
    ('01960000-000f-7001-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 27, 'ECassandraDbType.Uuid', 1),
    ('01960000-000f-7001-8001-000000000003'::uuid, 'Parameter @username', 'username', 19, 'ECassandraDbType.Text', 2),
    ('01960000-000f-7001-8001-000000000004'::uuid, 'Parameter @password', 'password', 19, 'ECassandraDbType.Text', 3),
    ('01960000-000f-7001-8001-000000000005'::uuid, 'Parameter @auth_type', 'auth_type', 9, 'ECassandraDbType.Int', 4),
    ('01960000-000f-7001-8001-000000000006'::uuid, 'Parameter @login_type', 'login_type', 9, 'ECassandraDbType.Int', 5),
    ('01960000-000f-7001-8001-000000000007'::uuid, 'Parameter @full_name', 'full_name', 19, 'ECassandraDbType.Text', 6),
    ('01960000-000f-7001-8001-000000000008'::uuid, 'Parameter @phone_number', 'phone_number', 19, 'ECassandraDbType.Text', 7),
    ('01960000-000f-7001-8001-000000000009'::uuid, 'Parameter @device_id', 'device_id', 19, 'ECassandraDbType.Text', 8),
    ('01960000-000f-7001-8001-00000000000a'::uuid, 'Parameter @token', 'token', 19, 'ECassandraDbType.Text', 9),
    ('01960000-000f-7001-8001-00000000000b'::uuid, 'Parameter @refresh_token', 'refresh_token', 19, 'ECassandraDbType.Text', 10),
    ('01960000-000f-7001-8001-00000000000c'::uuid, 'Parameter @permission', 'permission', 9, 'ECassandraDbType.Int', 11),
    ('01960000-000f-7001-8001-00000000000d'::uuid, 'Parameter @session_id', 'session_id', 19, 'ECassandraDbType.Text', 12),
    ('01960000-000f-7001-8001-00000000000e'::uuid, 'Parameter @minute_expire', 'minute_expire', 9, 'ECassandraDbType.Int', 13),
    ('01960000-000f-7001-8001-00000000000f'::uuid, 'Parameter @token_status', 'token_status', 9, 'ECassandraDbType.Int', 14),
    ('01960000-000f-7001-8001-000000000010'::uuid, 'Parameter @avatar_url', 'avatar_url', 19, 'ECassandraDbType.Text', 15),
    ('01960000-000f-7001-8001-000000000011'::uuid, 'Parameter @email', 'email', 19, 'ECassandraDbType.Text', 16),
    ('01960000-000f-7001-8001-000000000012'::uuid, 'Parameter @refresh_token_date', 'refresh_token_date', 21, 'ECassandraDbType.Timestamp', 17),
    ('01960000-000f-7001-8001-000000000013'::uuid, 'Parameter @last_sync_date', 'last_sync_date', 21, 'ECassandraDbType.Timestamp', 18),
    ('01960000-000f-7001-8001-000000000014'::uuid, 'Parameter @created_at', 'created_at', 21, 'ECassandraDbType.Timestamp', 19),
    ('01960000-000f-7001-8001-000000000015'::uuid, 'Parameter @updated_at', 'updated_at', 21, 'ECassandraDbType.Timestamp', 20)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_upsert' AND t.db_type = 1;

-- 16. account_login_info_get_by_session_id (db_type=1, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0010-7001-8000-000000000000'::uuid,
    'account_login_info_get_by_session_id',
    'Get login session by session_id',
    NULL,
    $sql$SELECT id, acc_srv_account_id, username, password, auth_type, login_type, full_name, phone_number, device_id, "token", refresh_token, permission, session_id, minute_expire, token_status, avatar_url, email, refresh_token_date, last_sync_date, created_at, updated_at FROM acc_srv_account_login WHERE session_id = ? ALLOW FILTERING$sql$,
    1,
    'AccountService.AuthenService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_get_by_session_id' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0010-7001-8001-000000000001'::uuid, 'Parameter @session_id', 'session_id', 19, 'ECassandraDbType.Text', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_info_get_by_session_id' AND t.db_type = 1;

-- 17. account_login_info_get_by_refresh_token (db_type=1, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0011-7001-8000-000000000000'::uuid,
    'account_login_info_get_by_refresh_token',
    'Get login session by refresh_token',
    NULL,
    $sql$SELECT id, acc_srv_account_id, username, password, auth_type, login_type, full_name, phone_number, device_id, "token", refresh_token, permission, session_id, minute_expire, token_status, avatar_url, email, refresh_token_date, last_sync_date, created_at, updated_at FROM acc_srv_account_login WHERE refresh_token = ? ALLOW FILTERING$sql$,
    1,
    'AccountService.AuthenService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_get_by_refresh_token' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0011-7001-8001-000000000001'::uuid, 'Parameter @refresh_token', 'refresh_token', 19, 'ECassandraDbType.Text', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_info_get_by_refresh_token' AND t.db_type = 1;

-- 18. account_login_logout_by_session_id (db_type=1, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0012-7001-8000-000000000000'::uuid,
    'account_login_logout_by_session_id',
    'Invalidate login session by session_id',
    NULL,
    $sql$SELECT id, acc_srv_account_id, session_id, token_status, updated_at FROM acc_srv_account_login WHERE session_id = ? ALLOW FILTERING$sql$,
    1,
    'AccountService.AuthenService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_logout_by_session_id' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0012-7001-8001-000000000001'::uuid, 'Parameter @session_id', 'session_id', 19, 'ECassandraDbType.Text', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_logout_by_session_id' AND t.db_type = 1;

-- 19. account_login_hist_insert (db_type=1, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0013-7001-8000-000000000000'::uuid,
    'account_login_hist_insert',
    'Insert login history record',
    NULL,
    $sql$INSERT INTO acc_srv_account_login_hist (id, acc_srv_account_id, username, password, auth_type, login_type, full_name, phone_number, device_id, "token", refresh_token, permission, session_id, minute_expire, token_status, avatar_url, email, refresh_token_date, last_sync_date, created_at, updated_at) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)$sql$,
    1,
    'AccountService.AuthenService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_hist_insert' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0013-7001-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'ECassandraDbType.Uuid', 0),
    ('01960000-0013-7001-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 27, 'ECassandraDbType.Uuid', 1),
    ('01960000-0013-7001-8001-000000000003'::uuid, 'Parameter @username', 'username', 19, 'ECassandraDbType.Text', 2),
    ('01960000-0013-7001-8001-000000000004'::uuid, 'Parameter @password', 'password', 19, 'ECassandraDbType.Text', 3),
    ('01960000-0013-7001-8001-000000000005'::uuid, 'Parameter @auth_type', 'auth_type', 9, 'ECassandraDbType.Int', 4),
    ('01960000-0013-7001-8001-000000000006'::uuid, 'Parameter @login_type', 'login_type', 9, 'ECassandraDbType.Int', 5),
    ('01960000-0013-7001-8001-000000000007'::uuid, 'Parameter @full_name', 'full_name', 19, 'ECassandraDbType.Text', 6),
    ('01960000-0013-7001-8001-000000000008'::uuid, 'Parameter @phone_number', 'phone_number', 19, 'ECassandraDbType.Text', 7),
    ('01960000-0013-7001-8001-000000000009'::uuid, 'Parameter @device_id', 'device_id', 19, 'ECassandraDbType.Text', 8),
    ('01960000-0013-7001-8001-00000000000a'::uuid, 'Parameter @token', 'token', 19, 'ECassandraDbType.Text', 9),
    ('01960000-0013-7001-8001-00000000000b'::uuid, 'Parameter @refresh_token', 'refresh_token', 19, 'ECassandraDbType.Text', 10),
    ('01960000-0013-7001-8001-00000000000c'::uuid, 'Parameter @permission', 'permission', 9, 'ECassandraDbType.Int', 11),
    ('01960000-0013-7001-8001-00000000000d'::uuid, 'Parameter @session_id', 'session_id', 19, 'ECassandraDbType.Text', 12),
    ('01960000-0013-7001-8001-00000000000e'::uuid, 'Parameter @minute_expire', 'minute_expire', 9, 'ECassandraDbType.Int', 13),
    ('01960000-0013-7001-8001-00000000000f'::uuid, 'Parameter @token_status', 'token_status', 9, 'ECassandraDbType.Int', 14),
    ('01960000-0013-7001-8001-000000000010'::uuid, 'Parameter @avatar_url', 'avatar_url', 19, 'ECassandraDbType.Text', 15),
    ('01960000-0013-7001-8001-000000000011'::uuid, 'Parameter @email', 'email', 19, 'ECassandraDbType.Text', 16),
    ('01960000-0013-7001-8001-000000000012'::uuid, 'Parameter @refresh_token_date', 'refresh_token_date', 21, 'ECassandraDbType.Timestamp', 17),
    ('01960000-0013-7001-8001-000000000013'::uuid, 'Parameter @last_sync_date', 'last_sync_date', 21, 'ECassandraDbType.Timestamp', 18),
    ('01960000-0013-7001-8001-000000000014'::uuid, 'Parameter @created_at', 'created_at', 21, 'ECassandraDbType.Timestamp', 19),
    ('01960000-0013-7001-8001-000000000015'::uuid, 'Parameter @updated_at', 'updated_at', 21, 'ECassandraDbType.Timestamp', 20)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_hist_insert' AND t.db_type = 1;

-- 20. account_group_upsert (db_type=1, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0014-7001-8000-000000000000'::uuid,
    'account_group_upsert',
    'Upsert account group membership',
    NULL,
    $sql$INSERT INTO acc_srv_account_group (id, acc_srv_account_leader_id, acc_srv_account_member, group_name, group_type, created_at, updated_at) VALUES (?, ?, ?, ?, ?, ?, ?)$sql$,
    1,
    'AccountService.AccountGroupService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_upsert' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0014-7001-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'ECassandraDbType.Uuid', 0),
    ('01960000-0014-7001-8001-000000000002'::uuid, 'Parameter @acc_srv_account_leader_id', 'acc_srv_account_leader_id', 27, 'ECassandraDbType.Uuid', 1),
    ('01960000-0014-7001-8001-000000000003'::uuid, 'Parameter @acc_srv_account_member', 'acc_srv_account_member', 27, 'ECassandraDbType.Uuid', 2),
    ('01960000-0014-7001-8001-000000000004'::uuid, 'Parameter @group_name', 'group_name', 19, 'ECassandraDbType.Text', 3),
    ('01960000-0014-7001-8001-000000000005'::uuid, 'Parameter @group_type', 'group_type', 9, 'ECassandraDbType.Int', 4),
    ('01960000-0014-7001-8001-000000000006'::uuid, 'Parameter @created_at', 'created_at', 21, 'ECassandraDbType.Timestamp', 5),
    ('01960000-0014-7001-8001-000000000007'::uuid, 'Parameter @updated_at', 'updated_at', 21, 'ECassandraDbType.Timestamp', 6)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_upsert' AND t.db_type = 1;

-- 21. account_group_get_by_group_ids (db_type=1, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0015-7001-8000-000000000000'::uuid,
    'account_group_get_by_group_ids',
    'Get account groups by group_ids with paging',
    NULL,
    $sql$SELECT id, acc_srv_account_leader_id, acc_srv_account_member, group_name, group_type, created_at, updated_at FROM acc_srv_account_group WHERE id IN ? LIMIT ?$sql$,
    1,
    'AccountService.AccountGroupService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_get_by_group_ids' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0015-7001-8001-000000000001'::uuid, 'Parameter @group_ids', 'group_ids', -2147483621, 'ECassandraDbType.List|Uuid', 0),
    ('01960000-0015-7001-8001-000000000002'::uuid, 'Parameter @page_size', 'page_size', 9, 'ECassandraDbType.Int', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_get_by_group_ids' AND t.db_type = 1;

-- 22. account_group_delete_member (db_type=1, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0016-7001-8000-000000000000'::uuid,
    'account_group_delete_member',
    'Delete account group member or group entry',
    NULL,
    $sql$DELETE FROM acc_srv_account_group WHERE id = ? AND acc_srv_account_leader_id = ? AND acc_srv_account_member = ?$sql$,
    1,
    'AccountService.AccountGroupService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_delete_member' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0016-7001-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'ECassandraDbType.Uuid', 0),
    ('01960000-0016-7001-8001-000000000002'::uuid, 'Parameter @acc_srv_account_leader_id', 'acc_srv_account_leader_id', 27, 'ECassandraDbType.Uuid', 1),
    ('01960000-0016-7001-8001-000000000003'::uuid, 'Parameter @acc_srv_account_member', 'acc_srv_account_member', 27, 'ECassandraDbType.Uuid', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_delete_member' AND t.db_type = 1;

-- 23. account_permission_controller_upsert (db_type=1, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0017-7001-8000-000000000000'::uuid,
    'account_permission_controller_upsert',
    'Upsert permission controller metadata',
    NULL,
    $sql$INSERT INTO acc_srv_account_permission_controller (host_code, version_id, code, permission, description, required_permission, created_at, updated_at) VALUES (?, ?, ?, ?, ?, ?, ?, ?)$sql$,
    1,
    'AccountService.AccountPermissionService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_controller_upsert' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0017-7001-8001-000000000001'::uuid, 'Parameter @host_code', 'host_code', 19, 'ECassandraDbType.Text', 0),
    ('01960000-0017-7001-8001-000000000002'::uuid, 'Parameter @version_id', 'version_id', 27, 'ECassandraDbType.Uuid', 1),
    ('01960000-0017-7001-8001-000000000003'::uuid, 'Parameter @code', 'code', 19, 'ECassandraDbType.Text', 2),
    ('01960000-0017-7001-8001-000000000004'::uuid, 'Parameter @permission', 'permission', 9, 'ECassandraDbType.Int', 3),
    ('01960000-0017-7001-8001-000000000005'::uuid, 'Parameter @description', 'description', 19, 'ECassandraDbType.Text', 4),
    ('01960000-0017-7001-8001-000000000006'::uuid, 'Parameter @required_permission', 'required_permission', 9, 'ECassandraDbType.Int', 5),
    ('01960000-0017-7001-8001-000000000007'::uuid, 'Parameter @created_at', 'created_at', 21, 'ECassandraDbType.Timestamp', 6),
    ('01960000-0017-7001-8001-000000000008'::uuid, 'Parameter @updated_at', 'updated_at', 21, 'ECassandraDbType.Timestamp', 7)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_controller_upsert' AND t.db_type = 1;

-- 24. account_permission_controller_get_by_codes (db_type=1, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0018-7001-8000-000000000000'::uuid,
    'account_permission_controller_get_by_codes',
    'Get permission controllers by codes',
    NULL,
    $sql$SELECT host_code, version_id, code, permission, description, required_permission, created_at, updated_at FROM acc_srv_account_permission_controller WHERE code IN ? ALLOW FILTERING$sql$,
    1,
    'AccountService.AccountPermissionService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_controller_get_by_codes' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0018-7001-8001-000000000001'::uuid, 'Parameter @codes', 'codes', -2147483629, 'ECassandraDbType.List|Text', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_controller_get_by_codes' AND t.db_type = 1;

-- 25. account_exception_controller_delete_old_version_by_host_code (db_type=1, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0019-7001-8000-000000000000'::uuid,
    'account_exception_controller_delete_old_version_by_host_code',
    'Delete outdated permission controllers for host_code',
    NULL,
    $sql$DELETE FROM acc_srv_account_permission_controller WHERE host_code = ?$sql$,
    1,
    'AccountService.AccountPermissionService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_delete_old_version_by_host_code' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0019-7001-8001-000000000001'::uuid, 'Parameter @host_code', 'host_code', 19, 'ECassandraDbType.Text', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_delete_old_version_by_host_code' AND t.db_type = 1;

-- 26. account_permission_exception_upsert (db_type=1, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001a-7001-8000-000000000000'::uuid,
    'account_permission_exception_upsert',
    'Upsert account permission exception',
    NULL,
    $sql$INSERT INTO acc_srv_account_permission_exception (acc_srv_account_id, acc_srv_account_permission_controller_code, access_permission, created_at, updated_at) VALUES (?, ?, ?, ?, ?)$sql$,
    1,
    'AccountService.AccountPermissionService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_upsert' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001a-7001-8001-000000000001'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 27, 'ECassandraDbType.Uuid', 0),
    ('01960000-001a-7001-8001-000000000002'::uuid, 'Parameter @acc_srv_account_permission_controller_code', 'acc_srv_account_permission_controller_code', 19, 'ECassandraDbType.Text', 1),
    ('01960000-001a-7001-8001-000000000003'::uuid, 'Parameter @access_permission', 'access_permission', 9, 'ECassandraDbType.Int', 2),
    ('01960000-001a-7001-8001-000000000004'::uuid, 'Parameter @created_at', 'created_at', 21, 'ECassandraDbType.Timestamp', 3),
    ('01960000-001a-7001-8001-000000000005'::uuid, 'Parameter @updated_at', 'updated_at', 21, 'ECassandraDbType.Timestamp', 4)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_exception_upsert' AND t.db_type = 1;

-- 27. account_exception_controller_get_by_account_id (db_type=1, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001b-7001-8000-000000000000'::uuid,
    'account_exception_controller_get_by_account_id',
    'Get permission exceptions by account_id',
    NULL,
    $sql$SELECT acc_srv_account_id, acc_srv_account_permission_controller_code, access_permission, created_at, updated_at FROM acc_srv_account_permission_exception WHERE acc_srv_account_id = ?$sql$,
    1,
    'AccountService.AccountPermissionService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_get_by_account_id' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001b-7001-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 27, 'ECassandraDbType.Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_get_by_account_id' AND t.db_type = 1;

-- 28. account_exception_controller_get_by_account_id_and_controller_codes (db_type=1, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001c-7001-8000-000000000000'::uuid,
    'account_exception_controller_get_by_account_id_and_controller_codes',
    'Get permission exceptions by account_id and controller_codes',
    NULL,
    $sql$SELECT acc_srv_account_id, acc_srv_account_permission_controller_code, access_permission, created_at, updated_at FROM acc_srv_account_permission_exception WHERE acc_srv_account_id = ? AND acc_srv_account_permission_controller_code IN ?$sql$,
    1,
    'AccountService.AccountPermissionService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_get_by_account_id_and_controller_codes' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001c-7001-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 27, 'ECassandraDbType.Uuid', 0),
    ('01960000-001c-7001-8001-000000000002'::uuid, 'Parameter @controller_codes', 'controller_codes', -2147483629, 'ECassandraDbType.List|Text', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_get_by_account_id_and_controller_codes' AND t.db_type = 1;

-- 29. account_group_permission_get_list_code_by_group_ids (db_type=1, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001d-7001-8000-000000000000'::uuid,
    'account_group_permission_get_list_code_by_group_ids',
    'Get distinct permission controller codes by group_ids',
    NULL,
    $sql$SELECT acc_srv_account_group_id, acc_srv_account_permission_controller_code, access_permission, created_at, updated_at FROM acc_srv_account_group_permission_controller WHERE acc_srv_account_group_id IN ?$sql$,
    1,
    'HCare.AccountService.PermissionControllerService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_permission_get_list_code_by_group_ids' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001d-7001-8001-000000000001'::uuid, 'Parameter @group_ids', 'group_ids', -2147483621, 'ECassandraDbType.List|Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_permission_get_list_code_by_group_ids' AND t.db_type = 1;

-- 30. account_login_info_to_hist (db_type=1, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001e-7001-8000-000000000000'::uuid,
    'account_login_info_to_hist',
    'Archive expired or logged-out login rows into login_hist',
    NULL,
    $sql$SELECT id, acc_srv_account_id, session_id, token_status FROM acc_srv_account_login WHERE token_status = 0 ALLOW FILTERING$sql$,
    1,
    'AccountService.AuthenService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_to_hist' AND db_type = 1);

-- 31. account_permission_exception_delete_orphaned (db_type=1, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001f-7001-8000-000000000000'::uuid,
    'account_permission_exception_delete_orphaned',
    'Delete orphaned permission exception rows',
    NULL,
    $sql$SELECT acc_srv_account_id, acc_srv_account_permission_controller_code FROM acc_srv_account_permission_exception LIMIT 1$sql$,
    1,
    'AccountService.AccountPermissionService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_delete_orphaned' AND db_type = 1);

-- 32. account_permission_exception_reconcile (db_type=1, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0020-7001-8000-000000000000'::uuid,
    'account_permission_exception_reconcile',
    'Reconcile redundant permission exceptions matching controller bitmask',
    NULL,
    $sql$SELECT acc_srv_account_id, acc_srv_account_permission_controller_code, access_permission FROM acc_srv_account_permission_exception WHERE acc_srv_account_permission_controller_code IN ? AND access_permission = ? ALLOW FILTERING$sql$,
    1,
    'AccountService.AccountPermissionService',
    1,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_reconcile' AND db_type = 1);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0020-7001-8001-000000000001'::uuid, 'Parameter @controller_codes', 'controller_codes', -2147483629, 'ECassandraDbType.List|Text', 0),
    ('01960000-0020-7001-8001-000000000002'::uuid, 'Parameter @enable_access', 'enable_access', 9, 'ECassandraDbType.Int', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_exception_reconcile' AND t.db_type = 1;

-- 1. account_insert (db_type=2, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0001-7002-8000-000000000000'::uuid,
    'account_insert',
    'Insert new account record',
    NULL,
    $sql$INSERT INTO acc_srv_account (id, username, password, full_name, phone_number, avatar_url, permission, email, status, created_at, updated_at) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)$sql$,
    1,
    'AccountService.AuthenticationService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_insert' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0001-7002-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'ECassandraDbType.Uuid', 0),
    ('01960000-0001-7002-8001-000000000002'::uuid, 'Parameter @username', 'username', 19, 'ECassandraDbType.Text', 1),
    ('01960000-0001-7002-8001-000000000003'::uuid, 'Parameter @password', 'password', 19, 'ECassandraDbType.Text', 2),
    ('01960000-0001-7002-8001-000000000004'::uuid, 'Parameter @full_name', 'full_name', 19, 'ECassandraDbType.Text', 3),
    ('01960000-0001-7002-8001-000000000005'::uuid, 'Parameter @phone_number', 'phone_number', 19, 'ECassandraDbType.Text', 4),
    ('01960000-0001-7002-8001-000000000006'::uuid, 'Parameter @avatar_url', 'avatar_url', 19, 'ECassandraDbType.Text', 5),
    ('01960000-0001-7002-8001-000000000007'::uuid, 'Parameter @permission', 'permission', 9, 'ECassandraDbType.Int', 6),
    ('01960000-0001-7002-8001-000000000008'::uuid, 'Parameter @email', 'email', 19, 'ECassandraDbType.Text', 7),
    ('01960000-0001-7002-8001-000000000009'::uuid, 'Parameter @status', 'status', 9, 'ECassandraDbType.Int', 8),
    ('01960000-0001-7002-8001-00000000000a'::uuid, 'Parameter @created_at', 'created_at', 21, 'ECassandraDbType.Timestamp', 9),
    ('01960000-0001-7002-8001-00000000000b'::uuid, 'Parameter @updated_at', 'updated_at', 21, 'ECassandraDbType.Timestamp', 10)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_insert' AND t.db_type = 2;

-- 2. account_get_by_id (db_type=2, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0002-7002-8000-000000000000'::uuid,
    'account_get_by_id',
    'Get account by primary id',
    NULL,
    $sql$SELECT id, username, password, full_name, phone_number, avatar_url, permission, email, status, created_at, updated_at FROM acc_srv_account WHERE id = ?$sql$,
    1,
    'AccountService.AuthenService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_id' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0002-7002-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'ECassandraDbType.Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_id' AND t.db_type = 2;

-- 3. account_get_by_ids (db_type=2, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0003-7002-8000-000000000000'::uuid,
    'account_get_by_ids',
    'Get accounts by list of ids',
    NULL,
    $sql$SELECT id, username, password, full_name, phone_number, avatar_url, permission, email, status, created_at, updated_at FROM acc_srv_account WHERE id IN ?$sql$,
    1,
    'AccountService.AuthenService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_ids' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0003-7002-8001-000000000001'::uuid, 'Parameter @ids', 'ids', -2147483621, 'ECassandraDbType.List|Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_ids' AND t.db_type = 2;

-- 4. account_get_by_username_or_phone_number_or_email (db_type=2, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0004-7002-8000-000000000000'::uuid,
    'account_get_by_username_or_phone_number_or_email',
    'Get accounts matching username, phone_number, or email',
    NULL,
    $sql$SELECT id, username, password, full_name, phone_number, avatar_url, permission, email, status, created_at, updated_at FROM acc_srv_account WHERE username = ? ALLOW FILTERING$sql$,
    1,
    'AccountService.AuthenService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_username_or_phone_number_or_email' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0004-7002-8001-000000000001'::uuid, 'Parameter @username', 'username', 19, 'ECassandraDbType.Text', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_username_or_phone_number_or_email' AND t.db_type = 2;

-- 5. account_get_by_username_and_password (db_type=2, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0005-7002-8000-000000000000'::uuid,
    'account_get_by_username_and_password',
    'Authenticate account by username/phone and password',
    NULL,
    $sql$SELECT id, username, password, full_name, phone_number, avatar_url, permission, email, status, created_at, updated_at FROM acc_srv_account WHERE username = ? AND password = ? ALLOW FILTERING$sql$,
    1,
    'AccountService.AuthenService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_username_and_password' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0005-7002-8001-000000000001'::uuid, 'Parameter @username', 'username', 19, 'ECassandraDbType.Text', 0),
    ('01960000-0005-7002-8001-000000000002'::uuid, 'Parameter @password', 'password', 19, 'ECassandraDbType.Text', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_username_and_password' AND t.db_type = 2;

-- 6. account_update_status (db_type=2, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0006-7002-8000-000000000000'::uuid,
    'account_update_status',
    'Update account status',
    NULL,
    $sql$UPDATE acc_srv_account SET status = ?, updated_at = ? WHERE id = ?$sql$,
    1,
    'AccountService.AccountService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_update_status' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0006-7002-8001-000000000001'::uuid, 'Parameter @status', 'status', 9, 'ECassandraDbType.Int', 0),
    ('01960000-0006-7002-8001-000000000002'::uuid, 'Parameter @updated_at', 'updated_at', 21, 'ECassandraDbType.Timestamp', 1),
    ('01960000-0006-7002-8001-000000000003'::uuid, 'Parameter @id', 'id', 27, 'ECassandraDbType.Uuid', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_update_status' AND t.db_type = 2;

-- 7. account_update_password (db_type=2, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0007-7002-8000-000000000000'::uuid,
    'account_update_password',
    'Update account password',
    NULL,
    $sql$UPDATE acc_srv_account SET password = ?, updated_at = ? WHERE id = ?$sql$,
    1,
    'AccountService.AccountService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_update_password' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0007-7002-8001-000000000001'::uuid, 'Parameter @password', 'password', 19, 'ECassandraDbType.Text', 0),
    ('01960000-0007-7002-8001-000000000002'::uuid, 'Parameter @updated_at', 'updated_at', 21, 'ECassandraDbType.Timestamp', 1),
    ('01960000-0007-7002-8001-000000000003'::uuid, 'Parameter @id', 'id', 27, 'ECassandraDbType.Uuid', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_update_password' AND t.db_type = 2;

-- 8. account_search (db_type=2, access_mode=1)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0008-7002-8000-000000000000'::uuid,
    'account_search',
    'Search active accounts with keyword, permissions, and paging',
    NULL,
    $sql$SELECT id, username, password, full_name, phone_number, avatar_url, permission, email, status, created_at, updated_at FROM acc_srv_account LIMIT ?$sql$,
    1,
    'AccountService.AccountService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_search' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0008-7002-8001-000000000001'::uuid, 'Parameter @page_size', 'page_size', 9, 'ECassandraDbType.Int', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_search' AND t.db_type = 2;

-- 9. account_info_upsert (db_type=2, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0009-7002-8000-000000000000'::uuid,
    'account_info_upsert',
    'Upsert account profile info',
    NULL,
    $sql$INSERT INTO acc_srv_account_info (id, acc_srv_account_id, full_name, date_of_birth, gender, occupation, marital_status, bio, website, social_links, identification_number, passport_number, tax_code, company_name, company_address, status, current_lang_code, created_at, updated_at) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)$sql$,
    1,
    'AccountService.AccountInfoService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_upsert' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0009-7002-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'ECassandraDbType.Uuid', 0),
    ('01960000-0009-7002-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 27, 'ECassandraDbType.Uuid', 1),
    ('01960000-0009-7002-8001-000000000003'::uuid, 'Parameter @full_name', 'full_name', 19, 'ECassandraDbType.Text', 2),
    ('01960000-0009-7002-8001-000000000004'::uuid, 'Parameter @date_of_birth', 'date_of_birth', 7, 'ECassandraDbType.Date', 3),
    ('01960000-0009-7002-8001-000000000005'::uuid, 'Parameter @gender', 'gender', 9, 'ECassandraDbType.Int', 4),
    ('01960000-0009-7002-8001-000000000006'::uuid, 'Parameter @occupation', 'occupation', 19, 'ECassandraDbType.Text', 5),
    ('01960000-0009-7002-8001-000000000007'::uuid, 'Parameter @marital_status', 'marital_status', 19, 'ECassandraDbType.Text', 6),
    ('01960000-0009-7002-8001-000000000008'::uuid, 'Parameter @bio', 'bio', 19, 'ECassandraDbType.Text', 7),
    ('01960000-0009-7002-8001-000000000009'::uuid, 'Parameter @website', 'website', 19, 'ECassandraDbType.Text', 8),
    ('01960000-0009-7002-8001-00000000000a'::uuid, 'Parameter @social_links', 'social_links', 19, 'ECassandraDbType.Text', 9),
    ('01960000-0009-7002-8001-00000000000b'::uuid, 'Parameter @identification_number', 'identification_number', 19, 'ECassandraDbType.Text', 10),
    ('01960000-0009-7002-8001-00000000000c'::uuid, 'Parameter @passport_number', 'passport_number', 19, 'ECassandraDbType.Text', 11),
    ('01960000-0009-7002-8001-00000000000d'::uuid, 'Parameter @tax_code', 'tax_code', 19, 'ECassandraDbType.Text', 12),
    ('01960000-0009-7002-8001-00000000000e'::uuid, 'Parameter @company_name', 'company_name', 19, 'ECassandraDbType.Text', 13),
    ('01960000-0009-7002-8001-00000000000f'::uuid, 'Parameter @company_address', 'company_address', 19, 'ECassandraDbType.Text', 14),
    ('01960000-0009-7002-8001-000000000010'::uuid, 'Parameter @status', 'status', 9, 'ECassandraDbType.Int', 15),
    ('01960000-0009-7002-8001-000000000011'::uuid, 'Parameter @current_lang_code', 'current_lang_code', 19, 'ECassandraDbType.Text', 16),
    ('01960000-0009-7002-8001-000000000012'::uuid, 'Parameter @created_at', 'created_at', 21, 'ECassandraDbType.Timestamp', 17),
    ('01960000-0009-7002-8001-000000000013'::uuid, 'Parameter @updated_at', 'updated_at', 21, 'ECassandraDbType.Timestamp', 18)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_upsert' AND t.db_type = 2;

-- 10. account_info_active_get_by_id (db_type=2, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000a-7002-8000-000000000000'::uuid,
    'account_info_active_get_by_id',
    'Get active account info by account id',
    NULL,
    $sql$SELECT id, acc_srv_account_id, full_name, date_of_birth, gender, occupation, marital_status, bio, website, social_links, identification_number, passport_number, tax_code, company_name, company_address, status, current_lang_code, created_at, updated_at FROM acc_srv_account_info WHERE acc_srv_account_id = ? AND status = 1 ALLOW FILTERING$sql$,
    1,
    'AccountService.AuthenService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_active_get_by_id' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000a-7002-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 27, 'ECassandraDbType.Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_active_get_by_id' AND t.db_type = 2;

-- 11. account_info_active_get_by_ids (db_type=2, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000b-7002-8000-000000000000'::uuid,
    'account_info_active_get_by_ids',
    'Get active account info by account ids',
    NULL,
    $sql$SELECT id, acc_srv_account_id, full_name, date_of_birth, gender, occupation, marital_status, bio, website, social_links, identification_number, passport_number, tax_code, company_name, company_address, status, current_lang_code, created_at, updated_at FROM acc_srv_account_info WHERE acc_srv_account_id IN ? AND status = 1 ALLOW FILTERING$sql$,
    1,
    'HCare.AccountService.AuthenticationService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_active_get_by_ids' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000b-7002-8001-000000000001'::uuid, 'Parameter @account_ids', 'account_ids', -2147483621, 'ECassandraDbType.List|Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_active_get_by_ids' AND t.db_type = 2;

-- 12. account_address_upsert (db_type=2, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000c-7002-8000-000000000000'::uuid,
    'account_address_upsert',
    'Upsert account address',
    NULL,
    $sql$INSERT INTO acc_srv_account_address (id, acc_srv_account_id, country_id, province_id, district_id, ward_id, address_line, address_type, province_code, created_at, updated_at) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)$sql$,
    1,
    'AccountService.AccountInfoService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_address_upsert' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000c-7002-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'ECassandraDbType.Uuid', 0),
    ('01960000-000c-7002-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 27, 'ECassandraDbType.Uuid', 1),
    ('01960000-000c-7002-8001-000000000003'::uuid, 'Parameter @country_id', 'country_id', 27, 'ECassandraDbType.Uuid', 2),
    ('01960000-000c-7002-8001-000000000004'::uuid, 'Parameter @province_id', 'province_id', 27, 'ECassandraDbType.Uuid', 3),
    ('01960000-000c-7002-8001-000000000005'::uuid, 'Parameter @district_id', 'district_id', 27, 'ECassandraDbType.Uuid', 4),
    ('01960000-000c-7002-8001-000000000006'::uuid, 'Parameter @ward_id', 'ward_id', 27, 'ECassandraDbType.Uuid', 5),
    ('01960000-000c-7002-8001-000000000007'::uuid, 'Parameter @address_line', 'address_line', 19, 'ECassandraDbType.Text', 6),
    ('01960000-000c-7002-8001-000000000008'::uuid, 'Parameter @address_type', 'address_type', 9, 'ECassandraDbType.Int', 7),
    ('01960000-000c-7002-8001-000000000009'::uuid, 'Parameter @province_code', 'province_code', 19, 'ECassandraDbType.Text', 8),
    ('01960000-000c-7002-8001-00000000000a'::uuid, 'Parameter @created_at', 'created_at', 21, 'ECassandraDbType.Timestamp', 9),
    ('01960000-000c-7002-8001-00000000000b'::uuid, 'Parameter @updated_at', 'updated_at', 21, 'ECassandraDbType.Timestamp', 10)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_address_upsert' AND t.db_type = 2;

-- 13. account_addresses_get_by_ids (db_type=2, access_mode=1)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000d-7002-8000-000000000000'::uuid,
    'account_addresses_get_by_ids',
    'Get account addresses by address ids',
    NULL,
    $sql$SELECT id, acc_srv_account_id, country_id, province_id, district_id, ward_id, address_line, address_type, province_code, created_at, updated_at FROM acc_srv_account_address WHERE id IN ?$sql$,
    1,
    'HCare.AccountService.AccountInfoService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_addresses_get_by_ids' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000d-7002-8001-000000000001'::uuid, 'Parameter @ids', 'ids', -2147483621, 'ECassandraDbType.List|Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_addresses_get_by_ids' AND t.db_type = 2;

-- 14. account_addresses_default_get_by_account_ids (db_type=2, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000e-7002-8000-000000000000'::uuid,
    'account_addresses_default_get_by_account_ids',
    'Get default addresses by account ids',
    NULL,
    $sql$SELECT id, acc_srv_account_id, country_id, province_id, district_id, ward_id, address_line, address_type, province_code, created_at, updated_at FROM acc_srv_account_address WHERE acc_srv_account_id IN ? AND address_type = 1 ALLOW FILTERING$sql$,
    1,
    'HCare.AccountService.AuthenticationService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_addresses_default_get_by_account_ids' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000e-7002-8001-000000000001'::uuid, 'Parameter @account_ids', 'account_ids', -2147483621, 'ECassandraDbType.List|Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_addresses_default_get_by_account_ids' AND t.db_type = 2;

-- 15. account_login_upsert (db_type=2, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000f-7002-8000-000000000000'::uuid,
    'account_login_upsert',
    'Upsert active login session',
    NULL,
    $sql$INSERT INTO acc_srv_account_login (id, acc_srv_account_id, username, password, auth_type, login_type, full_name, phone_number, device_id, "token", refresh_token, permission, session_id, minute_expire, token_status, avatar_url, email, refresh_token_date, last_sync_date, created_at, updated_at) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)$sql$,
    1,
    'AccountService.AuthenService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_upsert' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000f-7002-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'ECassandraDbType.Uuid', 0),
    ('01960000-000f-7002-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 27, 'ECassandraDbType.Uuid', 1),
    ('01960000-000f-7002-8001-000000000003'::uuid, 'Parameter @username', 'username', 19, 'ECassandraDbType.Text', 2),
    ('01960000-000f-7002-8001-000000000004'::uuid, 'Parameter @password', 'password', 19, 'ECassandraDbType.Text', 3),
    ('01960000-000f-7002-8001-000000000005'::uuid, 'Parameter @auth_type', 'auth_type', 9, 'ECassandraDbType.Int', 4),
    ('01960000-000f-7002-8001-000000000006'::uuid, 'Parameter @login_type', 'login_type', 9, 'ECassandraDbType.Int', 5),
    ('01960000-000f-7002-8001-000000000007'::uuid, 'Parameter @full_name', 'full_name', 19, 'ECassandraDbType.Text', 6),
    ('01960000-000f-7002-8001-000000000008'::uuid, 'Parameter @phone_number', 'phone_number', 19, 'ECassandraDbType.Text', 7),
    ('01960000-000f-7002-8001-000000000009'::uuid, 'Parameter @device_id', 'device_id', 19, 'ECassandraDbType.Text', 8),
    ('01960000-000f-7002-8001-00000000000a'::uuid, 'Parameter @token', 'token', 19, 'ECassandraDbType.Text', 9),
    ('01960000-000f-7002-8001-00000000000b'::uuid, 'Parameter @refresh_token', 'refresh_token', 19, 'ECassandraDbType.Text', 10),
    ('01960000-000f-7002-8001-00000000000c'::uuid, 'Parameter @permission', 'permission', 9, 'ECassandraDbType.Int', 11),
    ('01960000-000f-7002-8001-00000000000d'::uuid, 'Parameter @session_id', 'session_id', 19, 'ECassandraDbType.Text', 12),
    ('01960000-000f-7002-8001-00000000000e'::uuid, 'Parameter @minute_expire', 'minute_expire', 9, 'ECassandraDbType.Int', 13),
    ('01960000-000f-7002-8001-00000000000f'::uuid, 'Parameter @token_status', 'token_status', 9, 'ECassandraDbType.Int', 14),
    ('01960000-000f-7002-8001-000000000010'::uuid, 'Parameter @avatar_url', 'avatar_url', 19, 'ECassandraDbType.Text', 15),
    ('01960000-000f-7002-8001-000000000011'::uuid, 'Parameter @email', 'email', 19, 'ECassandraDbType.Text', 16),
    ('01960000-000f-7002-8001-000000000012'::uuid, 'Parameter @refresh_token_date', 'refresh_token_date', 21, 'ECassandraDbType.Timestamp', 17),
    ('01960000-000f-7002-8001-000000000013'::uuid, 'Parameter @last_sync_date', 'last_sync_date', 21, 'ECassandraDbType.Timestamp', 18),
    ('01960000-000f-7002-8001-000000000014'::uuid, 'Parameter @created_at', 'created_at', 21, 'ECassandraDbType.Timestamp', 19),
    ('01960000-000f-7002-8001-000000000015'::uuid, 'Parameter @updated_at', 'updated_at', 21, 'ECassandraDbType.Timestamp', 20)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_upsert' AND t.db_type = 2;

-- 16. account_login_info_get_by_session_id (db_type=2, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0010-7002-8000-000000000000'::uuid,
    'account_login_info_get_by_session_id',
    'Get login session by session_id',
    NULL,
    $sql$SELECT id, acc_srv_account_id, username, password, auth_type, login_type, full_name, phone_number, device_id, "token", refresh_token, permission, session_id, minute_expire, token_status, avatar_url, email, refresh_token_date, last_sync_date, created_at, updated_at FROM acc_srv_account_login WHERE session_id = ? ALLOW FILTERING$sql$,
    1,
    'AccountService.AuthenService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_get_by_session_id' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0010-7002-8001-000000000001'::uuid, 'Parameter @session_id', 'session_id', 19, 'ECassandraDbType.Text', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_info_get_by_session_id' AND t.db_type = 2;

-- 17. account_login_info_get_by_refresh_token (db_type=2, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0011-7002-8000-000000000000'::uuid,
    'account_login_info_get_by_refresh_token',
    'Get login session by refresh_token',
    NULL,
    $sql$SELECT id, acc_srv_account_id, username, password, auth_type, login_type, full_name, phone_number, device_id, "token", refresh_token, permission, session_id, minute_expire, token_status, avatar_url, email, refresh_token_date, last_sync_date, created_at, updated_at FROM acc_srv_account_login WHERE refresh_token = ? ALLOW FILTERING$sql$,
    1,
    'AccountService.AuthenService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_get_by_refresh_token' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0011-7002-8001-000000000001'::uuid, 'Parameter @refresh_token', 'refresh_token', 19, 'ECassandraDbType.Text', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_info_get_by_refresh_token' AND t.db_type = 2;

-- 18. account_login_logout_by_session_id (db_type=2, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0012-7002-8000-000000000000'::uuid,
    'account_login_logout_by_session_id',
    'Invalidate login session by session_id',
    NULL,
    $sql$SELECT id, acc_srv_account_id, session_id, token_status, updated_at FROM acc_srv_account_login WHERE session_id = ? ALLOW FILTERING$sql$,
    1,
    'AccountService.AuthenService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_logout_by_session_id' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0012-7002-8001-000000000001'::uuid, 'Parameter @session_id', 'session_id', 19, 'ECassandraDbType.Text', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_logout_by_session_id' AND t.db_type = 2;

-- 19. account_login_hist_insert (db_type=2, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0013-7002-8000-000000000000'::uuid,
    'account_login_hist_insert',
    'Insert login history record',
    NULL,
    $sql$INSERT INTO acc_srv_account_login_hist (id, acc_srv_account_id, username, password, auth_type, login_type, full_name, phone_number, device_id, "token", refresh_token, permission, session_id, minute_expire, token_status, avatar_url, email, refresh_token_date, last_sync_date, created_at, updated_at) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)$sql$,
    1,
    'AccountService.AuthenService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_hist_insert' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0013-7002-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'ECassandraDbType.Uuid', 0),
    ('01960000-0013-7002-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 27, 'ECassandraDbType.Uuid', 1),
    ('01960000-0013-7002-8001-000000000003'::uuid, 'Parameter @username', 'username', 19, 'ECassandraDbType.Text', 2),
    ('01960000-0013-7002-8001-000000000004'::uuid, 'Parameter @password', 'password', 19, 'ECassandraDbType.Text', 3),
    ('01960000-0013-7002-8001-000000000005'::uuid, 'Parameter @auth_type', 'auth_type', 9, 'ECassandraDbType.Int', 4),
    ('01960000-0013-7002-8001-000000000006'::uuid, 'Parameter @login_type', 'login_type', 9, 'ECassandraDbType.Int', 5),
    ('01960000-0013-7002-8001-000000000007'::uuid, 'Parameter @full_name', 'full_name', 19, 'ECassandraDbType.Text', 6),
    ('01960000-0013-7002-8001-000000000008'::uuid, 'Parameter @phone_number', 'phone_number', 19, 'ECassandraDbType.Text', 7),
    ('01960000-0013-7002-8001-000000000009'::uuid, 'Parameter @device_id', 'device_id', 19, 'ECassandraDbType.Text', 8),
    ('01960000-0013-7002-8001-00000000000a'::uuid, 'Parameter @token', 'token', 19, 'ECassandraDbType.Text', 9),
    ('01960000-0013-7002-8001-00000000000b'::uuid, 'Parameter @refresh_token', 'refresh_token', 19, 'ECassandraDbType.Text', 10),
    ('01960000-0013-7002-8001-00000000000c'::uuid, 'Parameter @permission', 'permission', 9, 'ECassandraDbType.Int', 11),
    ('01960000-0013-7002-8001-00000000000d'::uuid, 'Parameter @session_id', 'session_id', 19, 'ECassandraDbType.Text', 12),
    ('01960000-0013-7002-8001-00000000000e'::uuid, 'Parameter @minute_expire', 'minute_expire', 9, 'ECassandraDbType.Int', 13),
    ('01960000-0013-7002-8001-00000000000f'::uuid, 'Parameter @token_status', 'token_status', 9, 'ECassandraDbType.Int', 14),
    ('01960000-0013-7002-8001-000000000010'::uuid, 'Parameter @avatar_url', 'avatar_url', 19, 'ECassandraDbType.Text', 15),
    ('01960000-0013-7002-8001-000000000011'::uuid, 'Parameter @email', 'email', 19, 'ECassandraDbType.Text', 16),
    ('01960000-0013-7002-8001-000000000012'::uuid, 'Parameter @refresh_token_date', 'refresh_token_date', 21, 'ECassandraDbType.Timestamp', 17),
    ('01960000-0013-7002-8001-000000000013'::uuid, 'Parameter @last_sync_date', 'last_sync_date', 21, 'ECassandraDbType.Timestamp', 18),
    ('01960000-0013-7002-8001-000000000014'::uuid, 'Parameter @created_at', 'created_at', 21, 'ECassandraDbType.Timestamp', 19),
    ('01960000-0013-7002-8001-000000000015'::uuid, 'Parameter @updated_at', 'updated_at', 21, 'ECassandraDbType.Timestamp', 20)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_hist_insert' AND t.db_type = 2;

-- 20. account_group_upsert (db_type=2, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0014-7002-8000-000000000000'::uuid,
    'account_group_upsert',
    'Upsert account group membership',
    NULL,
    $sql$INSERT INTO acc_srv_account_group (id, acc_srv_account_leader_id, acc_srv_account_member, group_name, group_type, created_at, updated_at) VALUES (?, ?, ?, ?, ?, ?, ?)$sql$,
    1,
    'AccountService.AccountGroupService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_upsert' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0014-7002-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'ECassandraDbType.Uuid', 0),
    ('01960000-0014-7002-8001-000000000002'::uuid, 'Parameter @acc_srv_account_leader_id', 'acc_srv_account_leader_id', 27, 'ECassandraDbType.Uuid', 1),
    ('01960000-0014-7002-8001-000000000003'::uuid, 'Parameter @acc_srv_account_member', 'acc_srv_account_member', 27, 'ECassandraDbType.Uuid', 2),
    ('01960000-0014-7002-8001-000000000004'::uuid, 'Parameter @group_name', 'group_name', 19, 'ECassandraDbType.Text', 3),
    ('01960000-0014-7002-8001-000000000005'::uuid, 'Parameter @group_type', 'group_type', 9, 'ECassandraDbType.Int', 4),
    ('01960000-0014-7002-8001-000000000006'::uuid, 'Parameter @created_at', 'created_at', 21, 'ECassandraDbType.Timestamp', 5),
    ('01960000-0014-7002-8001-000000000007'::uuid, 'Parameter @updated_at', 'updated_at', 21, 'ECassandraDbType.Timestamp', 6)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_upsert' AND t.db_type = 2;

-- 21. account_group_get_by_group_ids (db_type=2, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0015-7002-8000-000000000000'::uuid,
    'account_group_get_by_group_ids',
    'Get account groups by group_ids with paging',
    NULL,
    $sql$SELECT id, acc_srv_account_leader_id, acc_srv_account_member, group_name, group_type, created_at, updated_at FROM acc_srv_account_group WHERE id IN ? LIMIT ?$sql$,
    1,
    'AccountService.AccountGroupService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_get_by_group_ids' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0015-7002-8001-000000000001'::uuid, 'Parameter @group_ids', 'group_ids', -2147483621, 'ECassandraDbType.List|Uuid', 0),
    ('01960000-0015-7002-8001-000000000002'::uuid, 'Parameter @page_size', 'page_size', 9, 'ECassandraDbType.Int', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_get_by_group_ids' AND t.db_type = 2;

-- 22. account_group_delete_member (db_type=2, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0016-7002-8000-000000000000'::uuid,
    'account_group_delete_member',
    'Delete account group member or group entry',
    NULL,
    $sql$DELETE FROM acc_srv_account_group WHERE id = ? AND acc_srv_account_leader_id = ? AND acc_srv_account_member = ?$sql$,
    1,
    'AccountService.AccountGroupService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_delete_member' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0016-7002-8001-000000000001'::uuid, 'Parameter @id', 'id', 27, 'ECassandraDbType.Uuid', 0),
    ('01960000-0016-7002-8001-000000000002'::uuid, 'Parameter @acc_srv_account_leader_id', 'acc_srv_account_leader_id', 27, 'ECassandraDbType.Uuid', 1),
    ('01960000-0016-7002-8001-000000000003'::uuid, 'Parameter @acc_srv_account_member', 'acc_srv_account_member', 27, 'ECassandraDbType.Uuid', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_delete_member' AND t.db_type = 2;

-- 23. account_permission_controller_upsert (db_type=2, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0017-7002-8000-000000000000'::uuid,
    'account_permission_controller_upsert',
    'Upsert permission controller metadata',
    NULL,
    $sql$INSERT INTO acc_srv_account_permission_controller (host_code, version_id, code, permission, description, required_permission, created_at, updated_at) VALUES (?, ?, ?, ?, ?, ?, ?, ?)$sql$,
    1,
    'AccountService.AccountPermissionService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_controller_upsert' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0017-7002-8001-000000000001'::uuid, 'Parameter @host_code', 'host_code', 19, 'ECassandraDbType.Text', 0),
    ('01960000-0017-7002-8001-000000000002'::uuid, 'Parameter @version_id', 'version_id', 27, 'ECassandraDbType.Uuid', 1),
    ('01960000-0017-7002-8001-000000000003'::uuid, 'Parameter @code', 'code', 19, 'ECassandraDbType.Text', 2),
    ('01960000-0017-7002-8001-000000000004'::uuid, 'Parameter @permission', 'permission', 9, 'ECassandraDbType.Int', 3),
    ('01960000-0017-7002-8001-000000000005'::uuid, 'Parameter @description', 'description', 19, 'ECassandraDbType.Text', 4),
    ('01960000-0017-7002-8001-000000000006'::uuid, 'Parameter @required_permission', 'required_permission', 9, 'ECassandraDbType.Int', 5),
    ('01960000-0017-7002-8001-000000000007'::uuid, 'Parameter @created_at', 'created_at', 21, 'ECassandraDbType.Timestamp', 6),
    ('01960000-0017-7002-8001-000000000008'::uuid, 'Parameter @updated_at', 'updated_at', 21, 'ECassandraDbType.Timestamp', 7)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_controller_upsert' AND t.db_type = 2;

-- 24. account_permission_controller_get_by_codes (db_type=2, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0018-7002-8000-000000000000'::uuid,
    'account_permission_controller_get_by_codes',
    'Get permission controllers by codes',
    NULL,
    $sql$SELECT host_code, version_id, code, permission, description, required_permission, created_at, updated_at FROM acc_srv_account_permission_controller WHERE code IN ? ALLOW FILTERING$sql$,
    1,
    'AccountService.AccountPermissionService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_controller_get_by_codes' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0018-7002-8001-000000000001'::uuid, 'Parameter @codes', 'codes', -2147483629, 'ECassandraDbType.List|Text', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_controller_get_by_codes' AND t.db_type = 2;

-- 25. account_exception_controller_delete_old_version_by_host_code (db_type=2, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0019-7002-8000-000000000000'::uuid,
    'account_exception_controller_delete_old_version_by_host_code',
    'Delete outdated permission controllers for host_code',
    NULL,
    $sql$DELETE FROM acc_srv_account_permission_controller WHERE host_code = ?$sql$,
    1,
    'AccountService.AccountPermissionService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_delete_old_version_by_host_code' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0019-7002-8001-000000000001'::uuid, 'Parameter @host_code', 'host_code', 19, 'ECassandraDbType.Text', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_delete_old_version_by_host_code' AND t.db_type = 2;

-- 26. account_permission_exception_upsert (db_type=2, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001a-7002-8000-000000000000'::uuid,
    'account_permission_exception_upsert',
    'Upsert account permission exception',
    NULL,
    $sql$INSERT INTO acc_srv_account_permission_exception (acc_srv_account_id, acc_srv_account_permission_controller_code, access_permission, created_at, updated_at) VALUES (?, ?, ?, ?, ?)$sql$,
    1,
    'AccountService.AccountPermissionService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_upsert' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001a-7002-8001-000000000001'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 27, 'ECassandraDbType.Uuid', 0),
    ('01960000-001a-7002-8001-000000000002'::uuid, 'Parameter @acc_srv_account_permission_controller_code', 'acc_srv_account_permission_controller_code', 19, 'ECassandraDbType.Text', 1),
    ('01960000-001a-7002-8001-000000000003'::uuid, 'Parameter @access_permission', 'access_permission', 9, 'ECassandraDbType.Int', 2),
    ('01960000-001a-7002-8001-000000000004'::uuid, 'Parameter @created_at', 'created_at', 21, 'ECassandraDbType.Timestamp', 3),
    ('01960000-001a-7002-8001-000000000005'::uuid, 'Parameter @updated_at', 'updated_at', 21, 'ECassandraDbType.Timestamp', 4)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_exception_upsert' AND t.db_type = 2;

-- 27. account_exception_controller_get_by_account_id (db_type=2, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001b-7002-8000-000000000000'::uuid,
    'account_exception_controller_get_by_account_id',
    'Get permission exceptions by account_id',
    NULL,
    $sql$SELECT acc_srv_account_id, acc_srv_account_permission_controller_code, access_permission, created_at, updated_at FROM acc_srv_account_permission_exception WHERE acc_srv_account_id = ?$sql$,
    1,
    'AccountService.AccountPermissionService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_get_by_account_id' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001b-7002-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 27, 'ECassandraDbType.Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_get_by_account_id' AND t.db_type = 2;

-- 28. account_exception_controller_get_by_account_id_and_controller_codes (db_type=2, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001c-7002-8000-000000000000'::uuid,
    'account_exception_controller_get_by_account_id_and_controller_codes',
    'Get permission exceptions by account_id and controller_codes',
    NULL,
    $sql$SELECT acc_srv_account_id, acc_srv_account_permission_controller_code, access_permission, created_at, updated_at FROM acc_srv_account_permission_exception WHERE acc_srv_account_id = ? AND acc_srv_account_permission_controller_code IN ?$sql$,
    1,
    'AccountService.AccountPermissionService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_get_by_account_id_and_controller_codes' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001c-7002-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 27, 'ECassandraDbType.Uuid', 0),
    ('01960000-001c-7002-8001-000000000002'::uuid, 'Parameter @controller_codes', 'controller_codes', -2147483629, 'ECassandraDbType.List|Text', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_get_by_account_id_and_controller_codes' AND t.db_type = 2;

-- 29. account_group_permission_get_list_code_by_group_ids (db_type=2, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001d-7002-8000-000000000000'::uuid,
    'account_group_permission_get_list_code_by_group_ids',
    'Get distinct permission controller codes by group_ids',
    NULL,
    $sql$SELECT acc_srv_account_group_id, acc_srv_account_permission_controller_code, access_permission, created_at, updated_at FROM acc_srv_account_group_permission_controller WHERE acc_srv_account_group_id IN ?$sql$,
    1,
    'HCare.AccountService.PermissionControllerService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_permission_get_list_code_by_group_ids' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001d-7002-8001-000000000001'::uuid, 'Parameter @group_ids', 'group_ids', -2147483621, 'ECassandraDbType.List|Uuid', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_permission_get_list_code_by_group_ids' AND t.db_type = 2;

-- 30. account_login_info_to_hist (db_type=2, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001e-7002-8000-000000000000'::uuid,
    'account_login_info_to_hist',
    'Archive expired or logged-out login rows into login_hist',
    NULL,
    $sql$SELECT id, acc_srv_account_id, session_id, token_status FROM acc_srv_account_login WHERE token_status = 0 ALLOW FILTERING$sql$,
    1,
    'AccountService.AuthenService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_to_hist' AND db_type = 2);

-- 31. account_permission_exception_delete_orphaned (db_type=2, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001f-7002-8000-000000000000'::uuid,
    'account_permission_exception_delete_orphaned',
    'Delete orphaned permission exception rows',
    NULL,
    $sql$SELECT acc_srv_account_id, acc_srv_account_permission_controller_code FROM acc_srv_account_permission_exception LIMIT 1$sql$,
    1,
    'AccountService.AccountPermissionService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_delete_orphaned' AND db_type = 2);

-- 32. account_permission_exception_reconcile (db_type=2, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0020-7002-8000-000000000000'::uuid,
    'account_permission_exception_reconcile',
    'Reconcile redundant permission exceptions matching controller bitmask',
    NULL,
    $sql$SELECT acc_srv_account_id, acc_srv_account_permission_controller_code, access_permission FROM acc_srv_account_permission_exception WHERE acc_srv_account_permission_controller_code IN ? AND access_permission = ? ALLOW FILTERING$sql$,
    1,
    'AccountService.AccountPermissionService',
    2,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_reconcile' AND db_type = 2);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0020-7002-8001-000000000001'::uuid, 'Parameter @controller_codes', 'controller_codes', -2147483629, 'ECassandraDbType.List|Text', 0),
    ('01960000-0020-7002-8001-000000000002'::uuid, 'Parameter @enable_access', 'enable_access', 9, 'ECassandraDbType.Int', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_exception_reconcile' AND t.db_type = 2;

COMMIT;

