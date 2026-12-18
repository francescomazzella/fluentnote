using Simplenote.Server.Auth;
using Simplenote.Server.Storage;
using System.Text;

namespace Simplenote.Server
{
    /// <summary>Account management from the command line, so the server needs no admin page.</summary>
    public static class Commands
    {
        public static int Run(string command, string? email, ServerStore store)
        {
            if (command == "users")
            {
                foreach (string user in store.ListUsers())
                {
                    Console.WriteLine(user);
                }

                return 0;
            }

            if (string.IsNullOrEmpty(email) || !email.Contains('@', StringComparison.Ordinal))
            {
                Console.Error.WriteLine($"Usage: simplenote-server {command} <email>");
                return 2;
            }

            return command switch
            {
                "adduser" when ReadNewPassword() is { } password =>
                    Report(store.AddUser(email, Passwords.Hash(password)), $"Added {email}.", $"{email} already exists."),
                "passwd" when ReadNewPassword() is { } password =>
                    Report(store.SetPassword(email, Passwords.Hash(password)), $"Changed the password of {email} and signed out its devices.", $"There's no {email}."),
                "deluser" => Report(store.RemoveUser(email), $"Removed {email} and its notes.", $"There's no {email}."),
                _ => 1,
            };
        }

        private static int Report(bool succeeded, string success, string failure)
        {
            (succeeded ? Console.Out : Console.Error).WriteLine(succeeded ? success : failure);
            return succeeded ? 0 : 1;
        }

        // Read from the terminal, not the command line, so passwords stay out of the shell history
        private static string? ReadNewPassword()
        {
            string password = Prompt("Password: ");
            if (password.Length < Passwords.MinimumLength)
            {
                Console.Error.WriteLine($"Use at least {Passwords.MinimumLength} characters.");
                return null;
            }

            if (!Console.IsInputRedirected && Prompt("Again: ") != password)
            {
                Console.Error.WriteLine("The passwords don't match.");
                return null;
            }

            return password;
        }

        private static string Prompt(string label)
        {
            Console.Write(label);
            if (Console.IsInputRedirected)
            {
                string line = Console.ReadLine() ?? string.Empty;
                Console.WriteLine();
                return line;
            }

            StringBuilder text = new();
            for (ConsoleKeyInfo key = Console.ReadKey(intercept: true); key.Key != ConsoleKey.Enter; key = Console.ReadKey(intercept: true))
            {
                if (key.Key == ConsoleKey.Backspace)
                {
                    text.Length = Math.Max(0, text.Length - 1);
                }
                else if (!char.IsControl(key.KeyChar))
                {
                    _ = text.Append(key.KeyChar);
                }
            }

            Console.WriteLine();
            return text.ToString();
        }
    }
}
