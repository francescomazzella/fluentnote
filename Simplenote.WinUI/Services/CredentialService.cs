using Simplenote.Sync.Auth;
using System.Runtime.InteropServices;
using Windows.Security.Credentials;

namespace Simplenote.WinUI.Services
{
    public sealed class CredentialService : ICredentialService
    {
        private const string ResourceName = "Simplenote";

        private readonly PasswordVault _vault = new();

        public AuthSession? Load()
        {
            IReadOnlyList<PasswordCredential> credentials = FindAll();
            if (credentials.Count == 0)
            {
                return null;
            }

            PasswordCredential credential = credentials[0];
            credential.RetrievePassword();
            return new AuthSession(credential.UserName, credential.Password);
        }

        public void Save(AuthSession session)
        {
            Clear();
            _vault.Add(new PasswordCredential(ResourceName, session.Email, session.AccessToken));
        }

        public void Clear()
        {
            IReadOnlyList<PasswordCredential> credentials = FindAll();
            foreach (PasswordCredential credential in credentials)
            {
                _vault.Remove(credential);
            }
        }

        private IReadOnlyList<PasswordCredential> FindAll()
        {
            try
            {
                return [.. _vault.FindAllByResource(ResourceName)];
            }
            catch (COMException)
            {
                return [];
            }
        }
    }
}
