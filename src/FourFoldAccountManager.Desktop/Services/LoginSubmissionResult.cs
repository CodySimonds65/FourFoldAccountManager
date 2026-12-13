namespace FourFoldAccountManager.Desktop.Services;

public enum LoginSubmissionResult
{
    Submitted,
    AlreadySignedIn,
    ViewNotOpen,
    NotOnLoginPage,
    LoginFieldsNotFound,
    NavigationFailed,
    TimedOut
}
