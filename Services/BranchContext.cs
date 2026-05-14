namespace HusnaPOS.Services;

/// <summary>
/// Holds the branch the user selected at the login screen.
/// Registered as Scoped so it is per-user-session (per Blazor circuit).
/// Sits between Login → DbConnectionFactory with NO circular reference:
///   Login sets SelectedBranch → DbConnectionFactory reads it → AuthService uses the factory.
/// </summary>
public class BranchContext
{
    public string SelectedBranch { get; set; } = "malir";
}
