namespace Simplenote.WinUI.Services
{
    public interface INavigationService
    {
        /// <summary>Shows the login page, with <paramref name="message"/> on it if given (such as why you were signed out).</summary>
        void ShowLogin(string? message = null);
        void ShowShell();
    }
}
