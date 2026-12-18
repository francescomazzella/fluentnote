using Simplenote.Sync.Auth;

namespace Simplenote.WinUI.Services
{
    public interface ICredentialService
    {
        AuthSession? Load();
        void Save(AuthSession session);
        void Clear();
    }
}
