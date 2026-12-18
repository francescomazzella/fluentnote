using System.Net.Mail;

namespace Simplenote.Core.Models
{
    public static class TagNames
    {
        public static bool IsEmail(string tag)
        {
            return tag.Contains('@') && MailAddress.TryCreate(tag, out MailAddress? mail) && mail.Address == tag;
        }
    }
}
