namespace MicroServices.Account.Definitions.NpOn.AccountConstant;

public static class AccountPermissionServiceQueryCode
{
    public const string AccountExceptionControllersGetByAccountId = "account_exception_controller_get_by_account_id";

    public const string AccountExceptionControllersGetByAccountIdAndControllerCodes =
        "account_exception_controller_get_by_account_id_and_controller_codes";

    public const string AccountExceptionControllersDeleteOldVersionByHostCode =
        "account_exception_controller_delete_old_version_by_host_code";

    public const string AccountPermissionControllerGetByCodes = 
        "account_permission_controller_get_by_codes";

    public const string AccountPermissionExceptionDeleteOrphaned =
        "account_permission_exception_delete_orphaned";

    public const string AccountPermissionExceptionsReconcile =
        "account_permission_exception_reconcile";
}