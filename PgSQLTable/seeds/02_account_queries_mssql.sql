-- Seed all 32 Account operations for EDb.Mssql (5)
BEGIN;

-- 1. account_insert (db_type=5, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0001-7005-8000-000000000000'::uuid,
    'account_insert',
    'Insert new account record',
    NULL,
    $sql$MERGE INTO dbo.acc_srv_account AS t
USING (SELECT @id AS id) AS s ON t.id = s.id
WHEN MATCHED THEN UPDATE SET username=@username, password=@password, full_name=@full_name, phone_number=@phone_number, avatar_url=@avatar_url, permission=@permission, email=@email, status=@status, updated_at=COALESCE(@updated_at, SYSUTCDATETIME())
WHEN NOT MATCHED THEN INSERT (id, username, password, full_name, phone_number, avatar_url, permission, email, status, created_at, updated_at)
VALUES (@id, @username, @password, @full_name, @phone_number, @avatar_url, @permission, @email, @status, COALESCE(@created_at, SYSUTCDATETIME()), COALESCE(@updated_at, SYSUTCDATETIME()));$sql$,
    1,
    'AccountService.AuthenticationService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_insert' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0001-7005-8001-000000000001'::uuid, 'Parameter @id', 'id', 14, 'SqlDbType.UniqueIdentifier', 0),
    ('01960000-0001-7005-8001-000000000002'::uuid, 'Parameter @username', 'username', 12, 'SqlDbType.NVarChar', 1),
    ('01960000-0001-7005-8001-000000000003'::uuid, 'Parameter @password', 'password', 12, 'SqlDbType.NVarChar', 2),
    ('01960000-0001-7005-8001-000000000004'::uuid, 'Parameter @full_name', 'full_name', 12, 'SqlDbType.NVarChar', 3),
    ('01960000-0001-7005-8001-000000000005'::uuid, 'Parameter @phone_number', 'phone_number', 12, 'SqlDbType.NVarChar', 4),
    ('01960000-0001-7005-8001-000000000006'::uuid, 'Parameter @avatar_url', 'avatar_url', 12, 'SqlDbType.NVarChar', 5),
    ('01960000-0001-7005-8001-000000000007'::uuid, 'Parameter @permission', 'permission', 8, 'SqlDbType.Int', 6),
    ('01960000-0001-7005-8001-000000000008'::uuid, 'Parameter @email', 'email', 12, 'SqlDbType.NVarChar', 7),
    ('01960000-0001-7005-8001-000000000009'::uuid, 'Parameter @status', 'status', 8, 'SqlDbType.Int', 8),
    ('01960000-0001-7005-8001-00000000000a'::uuid, 'Parameter @created_at', 'created_at', 33, 'SqlDbType.DateTime2', 9),
    ('01960000-0001-7005-8001-00000000000b'::uuid, 'Parameter @updated_at', 'updated_at', 33, 'SqlDbType.DateTime2', 10)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_insert' AND t.db_type = 5;

-- 2. account_get_by_id (db_type=5, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0002-7005-8000-000000000000'::uuid,
    'account_get_by_id',
    'Get account by primary id',
    NULL,
    $sql$SELECT * FROM dbo.acc_srv_account WHERE id = @id;$sql$,
    1,
    'AccountService.AuthenService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_id' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0002-7005-8001-000000000001'::uuid, 'Parameter @id', 'id', 14, 'SqlDbType.UniqueIdentifier', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_id' AND t.db_type = 5;

-- 3. account_get_by_ids (db_type=5, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0003-7005-8000-000000000000'::uuid,
    'account_get_by_ids',
    'Get accounts by list of ids',
    NULL,
    $sql$SELECT e.* FROM dbo.acc_srv_account e INNER JOIN STRING_SPLIT(@ids, ',') s ON e.id = TRY_CAST(LTRIM(RTRIM(s.value)) AS UNIQUEIDENTIFIER);$sql$,
    1,
    'AccountService.AuthenService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_ids' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0003-7005-8001-000000000001'::uuid, 'Parameter @ids', 'ids', 12, 'SqlDbType.NVarChar', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_ids' AND t.db_type = 5;

-- 4. account_get_by_username_or_phone_number_or_email (db_type=5, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0004-7005-8000-000000000000'::uuid,
    'account_get_by_username_or_phone_number_or_email',
    'Get accounts matching username, phone_number, or email',
    NULL,
    $sql$SELECT * FROM dbo.acc_srv_account WHERE LOWER(username) = LOWER(@username) OR LOWER(phone_number) = LOWER(@phone_number) OR LOWER(email) = LOWER(@email);$sql$,
    1,
    'AccountService.AuthenService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_username_or_phone_number_or_email' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0004-7005-8001-000000000001'::uuid, 'Parameter @username', 'username', 12, 'SqlDbType.NVarChar', 0),
    ('01960000-0004-7005-8001-000000000002'::uuid, 'Parameter @phone_number', 'phone_number', 12, 'SqlDbType.NVarChar', 1),
    ('01960000-0004-7005-8001-000000000003'::uuid, 'Parameter @email', 'email', 12, 'SqlDbType.NVarChar', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_username_or_phone_number_or_email' AND t.db_type = 5;

-- 5. account_get_by_username_and_password (db_type=5, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0005-7005-8000-000000000000'::uuid,
    'account_get_by_username_and_password',
    'Authenticate account by username/phone and password',
    NULL,
    $sql$SELECT * FROM dbo.acc_srv_account WHERE (LOWER(username) = LOWER(@username) OR phone_number = @username) AND password = @password;$sql$,
    1,
    'AccountService.AuthenService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_get_by_username_and_password' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0005-7005-8001-000000000001'::uuid, 'Parameter @username', 'username', 12, 'SqlDbType.NVarChar', 0),
    ('01960000-0005-7005-8001-000000000002'::uuid, 'Parameter @password', 'password', 12, 'SqlDbType.NVarChar', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_get_by_username_and_password' AND t.db_type = 5;

-- 6. account_update_status (db_type=5, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0006-7005-8000-000000000000'::uuid,
    'account_update_status',
    'Update account status',
    NULL,
    $sql$UPDATE dbo.acc_srv_account SET status = @status, updated_at = COALESCE(@updated_at, SYSUTCDATETIME()) WHERE id = @id;$sql$,
    1,
    'AccountService.AccountService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_update_status' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0006-7005-8001-000000000001'::uuid, 'Parameter @id', 'id', 14, 'SqlDbType.UniqueIdentifier', 0),
    ('01960000-0006-7005-8001-000000000002'::uuid, 'Parameter @status', 'status', 8, 'SqlDbType.Int', 1),
    ('01960000-0006-7005-8001-000000000003'::uuid, 'Parameter @updated_at', 'updated_at', 33, 'SqlDbType.DateTime2', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_update_status' AND t.db_type = 5;

-- 7. account_update_password (db_type=5, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0007-7005-8000-000000000000'::uuid,
    'account_update_password',
    'Update account password',
    NULL,
    $sql$UPDATE dbo.acc_srv_account SET password = @password, updated_at = COALESCE(@updated_at, SYSUTCDATETIME()) WHERE id = @id;$sql$,
    1,
    'AccountService.AccountService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_update_password' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0007-7005-8001-000000000001'::uuid, 'Parameter @id', 'id', 14, 'SqlDbType.UniqueIdentifier', 0),
    ('01960000-0007-7005-8001-000000000002'::uuid, 'Parameter @password', 'password', 12, 'SqlDbType.NVarChar', 1),
    ('01960000-0007-7005-8001-000000000003'::uuid, 'Parameter @updated_at', 'updated_at', 33, 'SqlDbType.DateTime2', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_update_password' AND t.db_type = 5;

-- 8. account_search (db_type=5, access_mode=1)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0008-7005-8000-000000000000'::uuid,
    'account_search',
    'Search active accounts with keyword, permissions, and paging',
    NULL,
    $sql$WITH filtered AS (
    SELECT a.*, COUNT(*) OVER () AS total_row
    FROM dbo.acc_srv_account a
    WHERE (@keyword IS NULL OR a.username LIKE '%' + @keyword + '%' OR a.full_name LIKE '%' + @keyword + '%')
      AND (@permissions IS NULL OR @permissions = '' OR EXISTS (SELECT 1 FROM STRING_SPLIT(@permissions, ',') p WHERE (a.permission & TRY_CAST(p.value AS INT)) = TRY_CAST(p.value AS INT)))
      AND a.status <> 0
)
SELECT * FROM filtered ORDER BY created_at OFFSET (@page_index * @page_size) ROWS FETCH NEXT @page_size ROWS ONLY;$sql$,
    1,
    'AccountService.AccountService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_search' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0008-7005-8001-000000000001'::uuid, 'Parameter @keyword', 'keyword', 12, 'SqlDbType.NVarChar', 0),
    ('01960000-0008-7005-8001-000000000002'::uuid, 'Parameter @permissions', 'permissions', 12, 'SqlDbType.NVarChar', 1),
    ('01960000-0008-7005-8001-000000000003'::uuid, 'Parameter @page_size', 'page_size', 8, 'SqlDbType.Int', 2),
    ('01960000-0008-7005-8001-000000000004'::uuid, 'Parameter @page_index', 'page_index', 8, 'SqlDbType.Int', 3)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_search' AND t.db_type = 5;

-- 9. account_info_upsert (db_type=5, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0009-7005-8000-000000000000'::uuid,
    'account_info_upsert',
    'Upsert account profile info',
    NULL,
    $sql$MERGE INTO dbo.acc_srv_account_info AS t
USING (SELECT @id AS id) AS s ON t.id = s.id
WHEN MATCHED THEN UPDATE SET full_name=@full_name, date_of_birth=@date_of_birth, gender=@gender, occupation=@occupation, marital_status=@marital_status, bio=@bio, website=@website, social_links=@social_links, identification_number=@identification_number, passport_number=@passport_number, tax_code=@tax_code, company_name=@company_name, company_address=@company_address, status=@status, current_lang_code=@current_lang_code, updated_at=COALESCE(@updated_at, SYSUTCDATETIME())
WHEN NOT MATCHED THEN INSERT (id, acc_srv_account_id, full_name, date_of_birth, gender, occupation, marital_status, bio, website, social_links, identification_number, passport_number, tax_code, company_name, company_address, status, current_lang_code, created_at, updated_at)
VALUES (@id, @acc_srv_account_id, @full_name, @date_of_birth, @gender, @occupation, @marital_status, @bio, @website, @social_links, @identification_number, @passport_number, @tax_code, @company_name, @company_address, @status, @current_lang_code, COALESCE(@created_at, SYSUTCDATETIME()), COALESCE(@updated_at, SYSUTCDATETIME()));$sql$,
    1,
    'AccountService.AccountInfoService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_upsert' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0009-7005-8001-000000000001'::uuid, 'Parameter @id', 'id', 14, 'SqlDbType.UniqueIdentifier', 0),
    ('01960000-0009-7005-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 14, 'SqlDbType.UniqueIdentifier', 1),
    ('01960000-0009-7005-8001-000000000003'::uuid, 'Parameter @full_name', 'full_name', 12, 'SqlDbType.NVarChar', 2),
    ('01960000-0009-7005-8001-000000000004'::uuid, 'Parameter @date_of_birth', 'date_of_birth', 31, 'SqlDbType.Date', 3),
    ('01960000-0009-7005-8001-000000000005'::uuid, 'Parameter @gender', 'gender', 8, 'SqlDbType.Int', 4),
    ('01960000-0009-7005-8001-000000000006'::uuid, 'Parameter @occupation', 'occupation', 12, 'SqlDbType.NVarChar', 5),
    ('01960000-0009-7005-8001-000000000007'::uuid, 'Parameter @marital_status', 'marital_status', 12, 'SqlDbType.NVarChar', 6),
    ('01960000-0009-7005-8001-000000000008'::uuid, 'Parameter @bio', 'bio', 12, 'SqlDbType.NVarChar', 7),
    ('01960000-0009-7005-8001-000000000009'::uuid, 'Parameter @website', 'website', 12, 'SqlDbType.NVarChar', 8),
    ('01960000-0009-7005-8001-00000000000a'::uuid, 'Parameter @social_links', 'social_links', 12, 'SqlDbType.NVarChar', 9),
    ('01960000-0009-7005-8001-00000000000b'::uuid, 'Parameter @identification_number', 'identification_number', 12, 'SqlDbType.NVarChar', 10),
    ('01960000-0009-7005-8001-00000000000c'::uuid, 'Parameter @passport_number', 'passport_number', 12, 'SqlDbType.NVarChar', 11),
    ('01960000-0009-7005-8001-00000000000d'::uuid, 'Parameter @tax_code', 'tax_code', 12, 'SqlDbType.NVarChar', 12),
    ('01960000-0009-7005-8001-00000000000e'::uuid, 'Parameter @company_name', 'company_name', 12, 'SqlDbType.NVarChar', 13),
    ('01960000-0009-7005-8001-00000000000f'::uuid, 'Parameter @company_address', 'company_address', 12, 'SqlDbType.NVarChar', 14),
    ('01960000-0009-7005-8001-000000000010'::uuid, 'Parameter @status', 'status', 8, 'SqlDbType.Int', 15),
    ('01960000-0009-7005-8001-000000000011'::uuid, 'Parameter @current_lang_code', 'current_lang_code', 12, 'SqlDbType.NVarChar', 16),
    ('01960000-0009-7005-8001-000000000012'::uuid, 'Parameter @created_at', 'created_at', 33, 'SqlDbType.DateTime2', 17),
    ('01960000-0009-7005-8001-000000000013'::uuid, 'Parameter @updated_at', 'updated_at', 33, 'SqlDbType.DateTime2', 18)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_upsert' AND t.db_type = 5;

-- 10. account_info_active_get_by_id (db_type=5, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000a-7005-8000-000000000000'::uuid,
    'account_info_active_get_by_id',
    'Get active account info by account id',
    NULL,
    $sql$SELECT * FROM dbo.acc_srv_account_info WHERE acc_srv_account_id = @account_id AND status = 1;$sql$,
    1,
    'AccountService.AuthenService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_active_get_by_id' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000a-7005-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 14, 'SqlDbType.UniqueIdentifier', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_active_get_by_id' AND t.db_type = 5;

-- 11. account_info_active_get_by_ids (db_type=5, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000b-7005-8000-000000000000'::uuid,
    'account_info_active_get_by_ids',
    'Get active account info by account ids',
    NULL,
    $sql$SELECT e.* FROM dbo.acc_srv_account_info e INNER JOIN STRING_SPLIT(@account_ids, ',') s ON e.acc_srv_account_id = TRY_CAST(LTRIM(RTRIM(s.value)) AS UNIQUEIDENTIFIER) WHERE e.status = 1;$sql$,
    1,
    'HCare.AccountService.AuthenticationService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_info_active_get_by_ids' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000b-7005-8001-000000000001'::uuid, 'Parameter @account_ids', 'account_ids', 12, 'SqlDbType.NVarChar', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_info_active_get_by_ids' AND t.db_type = 5;

-- 12. account_address_upsert (db_type=5, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000c-7005-8000-000000000000'::uuid,
    'account_address_upsert',
    'Upsert account address',
    NULL,
    $sql$MERGE INTO dbo.acc_srv_account_address AS t
USING (SELECT @id AS id) AS s ON t.id = s.id
WHEN MATCHED THEN UPDATE SET country_id=@country_id, province_id=@province_id, district_id=@district_id, ward_id=@ward_id, address_line=@address_line, address_type=@address_type, province_code=@province_code, updated_at=COALESCE(@updated_at, SYSUTCDATETIME())
WHEN NOT MATCHED THEN INSERT (id, acc_srv_account_id, country_id, province_id, district_id, ward_id, address_line, address_type, province_code, created_at, updated_at)
VALUES (@id, @acc_srv_account_id, @country_id, @province_id, @district_id, @ward_id, @address_line, @address_type, @province_code, COALESCE(@created_at, SYSUTCDATETIME()), COALESCE(@updated_at, SYSUTCDATETIME()));$sql$,
    1,
    'AccountService.AccountInfoService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_address_upsert' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000c-7005-8001-000000000001'::uuid, 'Parameter @id', 'id', 14, 'SqlDbType.UniqueIdentifier', 0),
    ('01960000-000c-7005-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 14, 'SqlDbType.UniqueIdentifier', 1),
    ('01960000-000c-7005-8001-000000000003'::uuid, 'Parameter @country_id', 'country_id', 14, 'SqlDbType.UniqueIdentifier', 2),
    ('01960000-000c-7005-8001-000000000004'::uuid, 'Parameter @province_id', 'province_id', 14, 'SqlDbType.UniqueIdentifier', 3),
    ('01960000-000c-7005-8001-000000000005'::uuid, 'Parameter @district_id', 'district_id', 14, 'SqlDbType.UniqueIdentifier', 4),
    ('01960000-000c-7005-8001-000000000006'::uuid, 'Parameter @ward_id', 'ward_id', 14, 'SqlDbType.UniqueIdentifier', 5),
    ('01960000-000c-7005-8001-000000000007'::uuid, 'Parameter @address_line', 'address_line', 12, 'SqlDbType.NVarChar', 6),
    ('01960000-000c-7005-8001-000000000008'::uuid, 'Parameter @address_type', 'address_type', 8, 'SqlDbType.Int', 7),
    ('01960000-000c-7005-8001-000000000009'::uuid, 'Parameter @province_code', 'province_code', 12, 'SqlDbType.NVarChar', 8),
    ('01960000-000c-7005-8001-00000000000a'::uuid, 'Parameter @created_at', 'created_at', 33, 'SqlDbType.DateTime2', 9),
    ('01960000-000c-7005-8001-00000000000b'::uuid, 'Parameter @updated_at', 'updated_at', 33, 'SqlDbType.DateTime2', 10)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_address_upsert' AND t.db_type = 5;

-- 13. account_addresses_get_by_ids (db_type=5, access_mode=1)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000d-7005-8000-000000000000'::uuid,
    'account_addresses_get_by_ids',
    'Get account addresses by address ids',
    NULL,
    $sql$SELECT e.* FROM dbo.acc_srv_account_address e INNER JOIN STRING_SPLIT(@ids, ',') s ON e.id = TRY_CAST(LTRIM(RTRIM(s.value)) AS UNIQUEIDENTIFIER);$sql$,
    1,
    'HCare.AccountService.AccountInfoService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_addresses_get_by_ids' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000d-7005-8001-000000000001'::uuid, 'Parameter @ids', 'ids', 12, 'SqlDbType.NVarChar', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_addresses_get_by_ids' AND t.db_type = 5;

-- 14. account_addresses_default_get_by_account_ids (db_type=5, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000e-7005-8000-000000000000'::uuid,
    'account_addresses_default_get_by_account_ids',
    'Get default addresses by account ids',
    NULL,
    $sql$SELECT e.* FROM dbo.acc_srv_account_address e INNER JOIN STRING_SPLIT(@account_ids, ',') s ON e.acc_srv_account_id = TRY_CAST(LTRIM(RTRIM(s.value)) AS UNIQUEIDENTIFIER) WHERE e.address_type = 1;$sql$,
    1,
    'HCare.AccountService.AuthenticationService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_addresses_default_get_by_account_ids' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000e-7005-8001-000000000001'::uuid, 'Parameter @account_ids', 'account_ids', 12, 'SqlDbType.NVarChar', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_addresses_default_get_by_account_ids' AND t.db_type = 5;

-- 15. account_login_upsert (db_type=5, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-000f-7005-8000-000000000000'::uuid,
    'account_login_upsert',
    'Upsert active login session',
    NULL,
    $sql$MERGE INTO dbo.acc_srv_account_login AS t
USING (SELECT @id AS id) AS s ON t.id = s.id
WHEN MATCHED THEN UPDATE SET token=@token, refresh_token=@refresh_token, permission=@permission, minute_expire=@minute_expire, token_status=@token_status, refresh_token_date=@refresh_token_date, last_sync_date=COALESCE(@last_sync_date, SYSUTCDATETIME()), updated_at=COALESCE(@updated_at, SYSUTCDATETIME())
WHEN NOT MATCHED THEN INSERT (id, acc_srv_account_id, username, password, auth_type, login_type, full_name, phone_number, device_id, token, refresh_token, permission, session_id, minute_expire, token_status, avatar_url, email, refresh_token_date, last_sync_date, created_at, updated_at)
VALUES (@id, @acc_srv_account_id, @username, @password, @auth_type, @login_type, @full_name, @phone_number, @device_id, @token, @refresh_token, @permission, @session_id, @minute_expire, @token_status, @avatar_url, @email, @refresh_token_date, COALESCE(@last_sync_date, SYSUTCDATETIME()), COALESCE(@created_at, SYSUTCDATETIME()), COALESCE(@updated_at, SYSUTCDATETIME()));$sql$,
    1,
    'AccountService.AuthenService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_upsert' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-000f-7005-8001-000000000001'::uuid, 'Parameter @id', 'id', 14, 'SqlDbType.UniqueIdentifier', 0),
    ('01960000-000f-7005-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 14, 'SqlDbType.UniqueIdentifier', 1),
    ('01960000-000f-7005-8001-000000000003'::uuid, 'Parameter @username', 'username', 12, 'SqlDbType.NVarChar', 2),
    ('01960000-000f-7005-8001-000000000004'::uuid, 'Parameter @password', 'password', 12, 'SqlDbType.NVarChar', 3),
    ('01960000-000f-7005-8001-000000000005'::uuid, 'Parameter @auth_type', 'auth_type', 8, 'SqlDbType.Int', 4),
    ('01960000-000f-7005-8001-000000000006'::uuid, 'Parameter @login_type', 'login_type', 8, 'SqlDbType.Int', 5),
    ('01960000-000f-7005-8001-000000000007'::uuid, 'Parameter @full_name', 'full_name', 12, 'SqlDbType.NVarChar', 6),
    ('01960000-000f-7005-8001-000000000008'::uuid, 'Parameter @phone_number', 'phone_number', 12, 'SqlDbType.NVarChar', 7),
    ('01960000-000f-7005-8001-000000000009'::uuid, 'Parameter @device_id', 'device_id', 12, 'SqlDbType.NVarChar', 8),
    ('01960000-000f-7005-8001-00000000000a'::uuid, 'Parameter @token', 'token', 12, 'SqlDbType.NVarChar', 9),
    ('01960000-000f-7005-8001-00000000000b'::uuid, 'Parameter @refresh_token', 'refresh_token', 12, 'SqlDbType.NVarChar', 10),
    ('01960000-000f-7005-8001-00000000000c'::uuid, 'Parameter @permission', 'permission', 8, 'SqlDbType.Int', 11),
    ('01960000-000f-7005-8001-00000000000d'::uuid, 'Parameter @session_id', 'session_id', 12, 'SqlDbType.NVarChar', 12),
    ('01960000-000f-7005-8001-00000000000e'::uuid, 'Parameter @minute_expire', 'minute_expire', 8, 'SqlDbType.Int', 13),
    ('01960000-000f-7005-8001-00000000000f'::uuid, 'Parameter @token_status', 'token_status', 8, 'SqlDbType.Int', 14),
    ('01960000-000f-7005-8001-000000000010'::uuid, 'Parameter @avatar_url', 'avatar_url', 12, 'SqlDbType.NVarChar', 15),
    ('01960000-000f-7005-8001-000000000011'::uuid, 'Parameter @email', 'email', 12, 'SqlDbType.NVarChar', 16),
    ('01960000-000f-7005-8001-000000000012'::uuid, 'Parameter @refresh_token_date', 'refresh_token_date', 33, 'SqlDbType.DateTime2', 17),
    ('01960000-000f-7005-8001-000000000013'::uuid, 'Parameter @last_sync_date', 'last_sync_date', 33, 'SqlDbType.DateTime2', 18),
    ('01960000-000f-7005-8001-000000000014'::uuid, 'Parameter @created_at', 'created_at', 33, 'SqlDbType.DateTime2', 19),
    ('01960000-000f-7005-8001-000000000015'::uuid, 'Parameter @updated_at', 'updated_at', 33, 'SqlDbType.DateTime2', 20)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_upsert' AND t.db_type = 5;

-- 16. account_login_info_get_by_session_id (db_type=5, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0010-7005-8000-000000000000'::uuid,
    'account_login_info_get_by_session_id',
    'Get login session by session_id',
    NULL,
    $sql$SELECT * FROM dbo.acc_srv_account_login WHERE session_id = @session_id;$sql$,
    1,
    'AccountService.AuthenService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_get_by_session_id' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0010-7005-8001-000000000001'::uuid, 'Parameter @session_id', 'session_id', 12, 'SqlDbType.NVarChar', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_info_get_by_session_id' AND t.db_type = 5;

-- 17. account_login_info_get_by_refresh_token (db_type=5, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0011-7005-8000-000000000000'::uuid,
    'account_login_info_get_by_refresh_token',
    'Get login session by refresh_token',
    NULL,
    $sql$SELECT * FROM dbo.acc_srv_account_login WHERE refresh_token = @refresh_token;$sql$,
    1,
    'AccountService.AuthenService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_get_by_refresh_token' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0011-7005-8001-000000000001'::uuid, 'Parameter @refresh_token', 'refresh_token', 12, 'SqlDbType.NVarChar', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_info_get_by_refresh_token' AND t.db_type = 5;

-- 18. account_login_logout_by_session_id (db_type=5, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0012-7005-8000-000000000000'::uuid,
    'account_login_logout_by_session_id',
    'Invalidate login session by session_id',
    NULL,
    $sql$UPDATE dbo.acc_srv_account_login SET token_status = 0, updated_at = COALESCE(@updated_at, SYSUTCDATETIME()) WHERE session_id = @session_id;$sql$,
    1,
    'AccountService.AuthenService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_logout_by_session_id' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0012-7005-8001-000000000001'::uuid, 'Parameter @session_id', 'session_id', 12, 'SqlDbType.NVarChar', 0),
    ('01960000-0012-7005-8001-000000000002'::uuid, 'Parameter @updated_at', 'updated_at', 33, 'SqlDbType.DateTime2', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_logout_by_session_id' AND t.db_type = 5;

-- 19. account_login_hist_insert (db_type=5, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0013-7005-8000-000000000000'::uuid,
    'account_login_hist_insert',
    'Insert login history record',
    NULL,
    $sql$IF NOT EXISTS (SELECT 1 FROM dbo.acc_srv_account_login_hist WHERE id = @id)
INSERT INTO dbo.acc_srv_account_login_hist (id, acc_srv_account_id, username, password, auth_type, login_type, full_name, phone_number, device_id, token, refresh_token, permission, session_id, minute_expire, token_status, avatar_url, email, refresh_token_date, last_sync_date, created_at, updated_at)
VALUES (@id, @acc_srv_account_id, @username, @password, @auth_type, @login_type, @full_name, @phone_number, @device_id, @token, @refresh_token, @permission, @session_id, @minute_expire, @token_status, @avatar_url, @email, @refresh_token_date, COALESCE(@last_sync_date, SYSUTCDATETIME()), COALESCE(@created_at, SYSUTCDATETIME()), COALESCE(@updated_at, SYSUTCDATETIME()));$sql$,
    1,
    'AccountService.AuthenService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_hist_insert' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0013-7005-8001-000000000001'::uuid, 'Parameter @id', 'id', 14, 'SqlDbType.UniqueIdentifier', 0),
    ('01960000-0013-7005-8001-000000000002'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 14, 'SqlDbType.UniqueIdentifier', 1),
    ('01960000-0013-7005-8001-000000000003'::uuid, 'Parameter @username', 'username', 12, 'SqlDbType.NVarChar', 2),
    ('01960000-0013-7005-8001-000000000004'::uuid, 'Parameter @password', 'password', 12, 'SqlDbType.NVarChar', 3),
    ('01960000-0013-7005-8001-000000000005'::uuid, 'Parameter @auth_type', 'auth_type', 8, 'SqlDbType.Int', 4),
    ('01960000-0013-7005-8001-000000000006'::uuid, 'Parameter @login_type', 'login_type', 8, 'SqlDbType.Int', 5),
    ('01960000-0013-7005-8001-000000000007'::uuid, 'Parameter @full_name', 'full_name', 12, 'SqlDbType.NVarChar', 6),
    ('01960000-0013-7005-8001-000000000008'::uuid, 'Parameter @phone_number', 'phone_number', 12, 'SqlDbType.NVarChar', 7),
    ('01960000-0013-7005-8001-000000000009'::uuid, 'Parameter @device_id', 'device_id', 12, 'SqlDbType.NVarChar', 8),
    ('01960000-0013-7005-8001-00000000000a'::uuid, 'Parameter @token', 'token', 12, 'SqlDbType.NVarChar', 9),
    ('01960000-0013-7005-8001-00000000000b'::uuid, 'Parameter @refresh_token', 'refresh_token', 12, 'SqlDbType.NVarChar', 10),
    ('01960000-0013-7005-8001-00000000000c'::uuid, 'Parameter @permission', 'permission', 8, 'SqlDbType.Int', 11),
    ('01960000-0013-7005-8001-00000000000d'::uuid, 'Parameter @session_id', 'session_id', 12, 'SqlDbType.NVarChar', 12),
    ('01960000-0013-7005-8001-00000000000e'::uuid, 'Parameter @minute_expire', 'minute_expire', 8, 'SqlDbType.Int', 13),
    ('01960000-0013-7005-8001-00000000000f'::uuid, 'Parameter @token_status', 'token_status', 8, 'SqlDbType.Int', 14),
    ('01960000-0013-7005-8001-000000000010'::uuid, 'Parameter @avatar_url', 'avatar_url', 12, 'SqlDbType.NVarChar', 15),
    ('01960000-0013-7005-8001-000000000011'::uuid, 'Parameter @email', 'email', 12, 'SqlDbType.NVarChar', 16),
    ('01960000-0013-7005-8001-000000000012'::uuid, 'Parameter @refresh_token_date', 'refresh_token_date', 33, 'SqlDbType.DateTime2', 17),
    ('01960000-0013-7005-8001-000000000013'::uuid, 'Parameter @last_sync_date', 'last_sync_date', 33, 'SqlDbType.DateTime2', 18),
    ('01960000-0013-7005-8001-000000000014'::uuid, 'Parameter @created_at', 'created_at', 33, 'SqlDbType.DateTime2', 19),
    ('01960000-0013-7005-8001-000000000015'::uuid, 'Parameter @updated_at', 'updated_at', 33, 'SqlDbType.DateTime2', 20)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_login_hist_insert' AND t.db_type = 5;

-- 20. account_group_upsert (db_type=5, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0014-7005-8000-000000000000'::uuid,
    'account_group_upsert',
    'Upsert account group membership',
    NULL,
    $sql$MERGE INTO dbo.acc_srv_account_group AS t
USING (SELECT @id AS id, @acc_srv_account_leader_id AS lid, @acc_srv_account_member AS mid) AS s
ON t.id = s.id AND t.acc_srv_account_leader_id = s.lid AND t.acc_srv_account_member = s.mid
WHEN MATCHED THEN UPDATE SET group_name=@group_name, group_type=@group_type, updated_at=COALESCE(@updated_at, SYSUTCDATETIME())
WHEN NOT MATCHED THEN INSERT (id, acc_srv_account_leader_id, acc_srv_account_member, group_name, group_type, created_at, updated_at)
VALUES (@id, @acc_srv_account_leader_id, @acc_srv_account_member, @group_name, @group_type, COALESCE(@created_at, SYSUTCDATETIME()), COALESCE(@updated_at, SYSUTCDATETIME()));$sql$,
    1,
    'AccountService.AccountGroupService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_upsert' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0014-7005-8001-000000000001'::uuid, 'Parameter @id', 'id', 14, 'SqlDbType.UniqueIdentifier', 0),
    ('01960000-0014-7005-8001-000000000002'::uuid, 'Parameter @acc_srv_account_leader_id', 'acc_srv_account_leader_id', 14, 'SqlDbType.UniqueIdentifier', 1),
    ('01960000-0014-7005-8001-000000000003'::uuid, 'Parameter @acc_srv_account_member', 'acc_srv_account_member', 14, 'SqlDbType.UniqueIdentifier', 2),
    ('01960000-0014-7005-8001-000000000004'::uuid, 'Parameter @group_name', 'group_name', 12, 'SqlDbType.NVarChar', 3),
    ('01960000-0014-7005-8001-000000000005'::uuid, 'Parameter @group_type', 'group_type', 8, 'SqlDbType.Int', 4),
    ('01960000-0014-7005-8001-000000000006'::uuid, 'Parameter @created_at', 'created_at', 33, 'SqlDbType.DateTime2', 5),
    ('01960000-0014-7005-8001-000000000007'::uuid, 'Parameter @updated_at', 'updated_at', 33, 'SqlDbType.DateTime2', 6)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_upsert' AND t.db_type = 5;

-- 21. account_group_get_by_group_ids (db_type=5, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0015-7005-8000-000000000000'::uuid,
    'account_group_get_by_group_ids',
    'Get account groups by group_ids with paging',
    NULL,
    $sql$SELECT e.* FROM dbo.acc_srv_account_group e INNER JOIN STRING_SPLIT(@group_ids, ',') s ON e.id = TRY_CAST(LTRIM(RTRIM(s.value)) AS UNIQUEIDENTIFIER) ORDER BY e.id, e.created_at OFFSET (@page_index * @page_size) ROWS FETCH NEXT @page_size ROWS ONLY;$sql$,
    1,
    'AccountService.AccountGroupService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_get_by_group_ids' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0015-7005-8001-000000000001'::uuid, 'Parameter @group_ids', 'group_ids', 12, 'SqlDbType.NVarChar', 0),
    ('01960000-0015-7005-8001-000000000002'::uuid, 'Parameter @page_size', 'page_size', 8, 'SqlDbType.Int', 1),
    ('01960000-0015-7005-8001-000000000003'::uuid, 'Parameter @page_index', 'page_index', 8, 'SqlDbType.Int', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_get_by_group_ids' AND t.db_type = 5;

-- 22. account_group_delete_member (db_type=5, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0016-7005-8000-000000000000'::uuid,
    'account_group_delete_member',
    'Delete account group member or group entry',
    NULL,
    $sql$DELETE FROM dbo.acc_srv_account_group WHERE id = @id AND acc_srv_account_leader_id = @acc_srv_account_leader_id AND acc_srv_account_member = @acc_srv_account_member;$sql$,
    1,
    'AccountService.AccountGroupService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_delete_member' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0016-7005-8001-000000000001'::uuid, 'Parameter @id', 'id', 14, 'SqlDbType.UniqueIdentifier', 0),
    ('01960000-0016-7005-8001-000000000002'::uuid, 'Parameter @acc_srv_account_leader_id', 'acc_srv_account_leader_id', 14, 'SqlDbType.UniqueIdentifier', 1),
    ('01960000-0016-7005-8001-000000000003'::uuid, 'Parameter @acc_srv_account_member', 'acc_srv_account_member', 14, 'SqlDbType.UniqueIdentifier', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_delete_member' AND t.db_type = 5;

-- 23. account_permission_controller_upsert (db_type=5, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0017-7005-8000-000000000000'::uuid,
    'account_permission_controller_upsert',
    'Upsert permission controller metadata',
    NULL,
    $sql$MERGE INTO dbo.acc_srv_account_permission_controller AS t
USING (SELECT @host_code AS host_code, @code AS code) AS s ON t.host_code = s.host_code AND t.code = s.code
WHEN MATCHED THEN UPDATE SET version_id=@version_id, permission=@permission, description=@description, required_permission=@required_permission, updated_at=COALESCE(@updated_at, SYSUTCDATETIME())
WHEN NOT MATCHED THEN INSERT (host_code, version_id, code, permission, description, required_permission, created_at, updated_at)
VALUES (@host_code, @version_id, @code, @permission, @description, @required_permission, COALESCE(@created_at, SYSUTCDATETIME()), COALESCE(@updated_at, SYSUTCDATETIME()));$sql$,
    1,
    'AccountService.AccountPermissionService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_controller_upsert' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0017-7005-8001-000000000001'::uuid, 'Parameter @host_code', 'host_code', 12, 'SqlDbType.NVarChar', 0),
    ('01960000-0017-7005-8001-000000000002'::uuid, 'Parameter @version_id', 'version_id', 14, 'SqlDbType.UniqueIdentifier', 1),
    ('01960000-0017-7005-8001-000000000003'::uuid, 'Parameter @code', 'code', 12, 'SqlDbType.NVarChar', 2),
    ('01960000-0017-7005-8001-000000000004'::uuid, 'Parameter @permission', 'permission', 8, 'SqlDbType.Int', 3),
    ('01960000-0017-7005-8001-000000000005'::uuid, 'Parameter @description', 'description', 12, 'SqlDbType.NVarChar', 4),
    ('01960000-0017-7005-8001-000000000006'::uuid, 'Parameter @required_permission', 'required_permission', 8, 'SqlDbType.Int', 5),
    ('01960000-0017-7005-8001-000000000007'::uuid, 'Parameter @created_at', 'created_at', 33, 'SqlDbType.DateTime2', 6),
    ('01960000-0017-7005-8001-000000000008'::uuid, 'Parameter @updated_at', 'updated_at', 33, 'SqlDbType.DateTime2', 7)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_controller_upsert' AND t.db_type = 5;

-- 24. account_permission_controller_get_by_codes (db_type=5, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0018-7005-8000-000000000000'::uuid,
    'account_permission_controller_get_by_codes',
    'Get permission controllers by codes',
    NULL,
    $sql$SELECT e.* FROM dbo.acc_srv_account_permission_controller e INNER JOIN STRING_SPLIT(@codes, ',') s ON e.code = LTRIM(RTRIM(s.value));$sql$,
    1,
    'AccountService.AccountPermissionService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_controller_get_by_codes' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0018-7005-8001-000000000001'::uuid, 'Parameter @codes', 'codes', 12, 'SqlDbType.NVarChar', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_controller_get_by_codes' AND t.db_type = 5;

-- 25. account_exception_controller_delete_old_version_by_host_code (db_type=5, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0019-7005-8000-000000000000'::uuid,
    'account_exception_controller_delete_old_version_by_host_code',
    'Delete outdated permission controllers for host_code',
    NULL,
    $sql$DELETE FROM dbo.acc_srv_account_permission_controller WHERE host_code = @host_code AND version_id <> @version_id;$sql$,
    1,
    'AccountService.AccountPermissionService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_delete_old_version_by_host_code' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0019-7005-8001-000000000001'::uuid, 'Parameter @host_code', 'host_code', 12, 'SqlDbType.NVarChar', 0),
    ('01960000-0019-7005-8001-000000000002'::uuid, 'Parameter @version_id', 'version_id', 14, 'SqlDbType.UniqueIdentifier', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_delete_old_version_by_host_code' AND t.db_type = 5;

-- 26. account_permission_exception_upsert (db_type=5, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001a-7005-8000-000000000000'::uuid,
    'account_permission_exception_upsert',
    'Upsert account permission exception',
    NULL,
    $sql$MERGE INTO dbo.acc_srv_account_permission_exception AS t
USING (SELECT @acc_srv_account_id AS aid, @acc_srv_account_permission_controller_code AS ccode) AS s
ON t.acc_srv_account_id = s.aid AND t.acc_srv_account_permission_controller_code = s.ccode
WHEN MATCHED THEN UPDATE SET access_permission=@access_permission, updated_at=COALESCE(@updated_at, SYSUTCDATETIME())
WHEN NOT MATCHED THEN INSERT (acc_srv_account_id, acc_srv_account_permission_controller_code, access_permission, created_at, updated_at)
VALUES (@acc_srv_account_id, @acc_srv_account_permission_controller_code, @access_permission, COALESCE(@created_at, SYSUTCDATETIME()), COALESCE(@updated_at, SYSUTCDATETIME()));$sql$,
    1,
    'AccountService.AccountPermissionService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_upsert' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001a-7005-8001-000000000001'::uuid, 'Parameter @acc_srv_account_id', 'acc_srv_account_id', 14, 'SqlDbType.UniqueIdentifier', 0),
    ('01960000-001a-7005-8001-000000000002'::uuid, 'Parameter @acc_srv_account_permission_controller_code', 'acc_srv_account_permission_controller_code', 12, 'SqlDbType.NVarChar', 1),
    ('01960000-001a-7005-8001-000000000003'::uuid, 'Parameter @access_permission', 'access_permission', 8, 'SqlDbType.Int', 2),
    ('01960000-001a-7005-8001-000000000004'::uuid, 'Parameter @created_at', 'created_at', 33, 'SqlDbType.DateTime2', 3),
    ('01960000-001a-7005-8001-000000000005'::uuid, 'Parameter @updated_at', 'updated_at', 33, 'SqlDbType.DateTime2', 4)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_exception_upsert' AND t.db_type = 5;

-- 27. account_exception_controller_get_by_account_id (db_type=5, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001b-7005-8000-000000000000'::uuid,
    'account_exception_controller_get_by_account_id',
    'Get permission exceptions by account_id',
    NULL,
    $sql$SELECT * FROM dbo.acc_srv_account_permission_exception WHERE acc_srv_account_id = @account_id;$sql$,
    1,
    'AccountService.AccountPermissionService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_get_by_account_id' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001b-7005-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 14, 'SqlDbType.UniqueIdentifier', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_get_by_account_id' AND t.db_type = 5;

-- 28. account_exception_controller_get_by_account_id_and_controller_codes (db_type=5, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001c-7005-8000-000000000000'::uuid,
    'account_exception_controller_get_by_account_id_and_controller_codes',
    'Get permission exceptions by account_id and controller_codes',
    NULL,
    $sql$SELECT e.* FROM dbo.acc_srv_account_permission_exception e INNER JOIN STRING_SPLIT(@controller_codes, ',') s ON e.acc_srv_account_permission_controller_code = LTRIM(RTRIM(s.value)) WHERE e.acc_srv_account_id = @account_id;$sql$,
    1,
    'AccountService.AccountPermissionService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_exception_controller_get_by_account_id_and_controller_codes' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001c-7005-8001-000000000001'::uuid, 'Parameter @account_id', 'account_id', 14, 'SqlDbType.UniqueIdentifier', 0),
    ('01960000-001c-7005-8001-000000000002'::uuid, 'Parameter @controller_codes', 'controller_codes', 12, 'SqlDbType.NVarChar', 1)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_exception_controller_get_by_account_id_and_controller_codes' AND t.db_type = 5;

-- 29. account_group_permission_get_list_code_by_group_ids (db_type=5, access_mode=2)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001d-7005-8000-000000000000'::uuid,
    'account_group_permission_get_list_code_by_group_ids',
    'Get distinct permission controller codes by group_ids',
    NULL,
    $sql$WITH ranked AS (
    SELECT e.*, ROW_NUMBER() OVER (PARTITION BY e.acc_srv_account_permission_controller_code ORDER BY e.created_at DESC) AS rn
    FROM dbo.acc_srv_account_group_permission_controller e
    INNER JOIN STRING_SPLIT(@group_ids, ',') s ON e.acc_srv_account_group_id = TRY_CAST(LTRIM(RTRIM(s.value)) AS UNIQUEIDENTIFIER)
)
SELECT * FROM ranked WHERE rn = 1;$sql$,
    1,
    'HCare.AccountService.PermissionControllerService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_group_permission_get_list_code_by_group_ids' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-001d-7005-8001-000000000001'::uuid, 'Parameter @group_ids', 'group_ids', 12, 'SqlDbType.NVarChar', 0)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_group_permission_get_list_code_by_group_ids' AND t.db_type = 5;

-- 30. account_login_info_to_hist (db_type=5, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001e-7005-8000-000000000000'::uuid,
    'account_login_info_to_hist',
    'Archive expired or logged-out login rows into login_hist',
    NULL,
    $sql$DELETE FROM dbo.acc_srv_account_login
OUTPUT DELETED.* INTO dbo.acc_srv_account_login_hist
WHERE token_status = 0 OR refresh_token_date < SYSUTCDATETIME();
UPDATE dbo.acc_srv_account_login SET last_sync_date = SYSUTCDATETIME();$sql$,
    1,
    'AccountService.AuthenService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_login_info_to_hist' AND db_type = 5);

-- 31. account_permission_exception_delete_orphaned (db_type=5, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-001f-7005-8000-000000000000'::uuid,
    'account_permission_exception_delete_orphaned',
    'Delete orphaned permission exception rows',
    NULL,
    $sql$DELETE e FROM dbo.acc_srv_account_permission_exception e
WHERE NOT EXISTS (SELECT 1 FROM dbo.acc_srv_account_permission_controller c WHERE c.code = e.acc_srv_account_permission_controller_code);$sql$,
    1,
    'AccountService.AccountPermissionService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_delete_orphaned' AND db_type = 5);

-- 32. account_permission_exception_reconcile (db_type=5, access_mode=3)
INSERT INTO public.tblmaster (id, code, description, execfunc, query, exectype, service_name, db_type, access_mode)
VALUES (
    '01960000-0020-7005-8000-000000000000'::uuid,
    'account_permission_exception_reconcile',
    'Reconcile redundant permission exceptions matching controller bitmask',
    NULL,
    $sql$DELETE e
FROM dbo.acc_srv_account_permission_exception e
INNER JOIN dbo.acc_srv_account a ON e.acc_srv_account_id = a.id
INNER JOIN dbo.acc_srv_account_permission_controller c ON e.acc_srv_account_permission_controller_code = c.code
INNER JOIN STRING_SPLIT(@controller_codes, ',') s ON c.code = LTRIM(RTRIM(s.value))
WHERE (
    ((COALESCE(a.permission, 0) & c.permission) <> 0 AND (c.required_permission IS NULL OR c.required_permission = 0 OR (COALESCE(a.permission, 0) & c.required_permission) <> 0) AND e.access_permission = @enable_access)
    OR
    (((COALESCE(a.permission, 0) & c.permission) = 0 OR (c.required_permission IS NOT NULL AND c.required_permission <> 0 AND (COALESCE(a.permission, 0) & c.required_permission) = 0)) AND e.access_permission = @disable_access)
);$sql$,
    1,
    'AccountService.AccountPermissionService',
    5,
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
WHERE tblmaster_id = (SELECT id FROM public.tblmaster WHERE code = 'account_permission_exception_reconcile' AND db_type = 5);

INSERT INTO public.fld_query_master (id, description, tblmaster_id, field_name, field_type, field_type_string, order_sort)
SELECT v.id, v.description, t.id, v.field_name, v.field_type, v.field_type_string, v.order_sort
FROM public.tblmaster t
CROSS JOIN (VALUES
    ('01960000-0020-7005-8001-000000000001'::uuid, 'Parameter @controller_codes', 'controller_codes', 12, 'SqlDbType.NVarChar', 0),
    ('01960000-0020-7005-8001-000000000002'::uuid, 'Parameter @enable_access', 'enable_access', 8, 'SqlDbType.Int', 1),
    ('01960000-0020-7005-8001-000000000003'::uuid, 'Parameter @disable_access', 'disable_access', 8, 'SqlDbType.Int', 2)
) AS v(id, description, field_name, field_type, field_type_string, order_sort)
WHERE t.code = 'account_permission_exception_reconcile' AND t.db_type = 5;

COMMIT;

