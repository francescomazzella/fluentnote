using Simplenote.Server;
using Simplenote.Server.Auth;
using Simplenote.Server.Storage;

// simplenote-server [adduser|passwd|deluser <email> | users] [--Server:DatabasePath=...]
string[] commands = ["adduser", "passwd", "deluser", "users"];
bool isCommand = args.Length > 0 && commands.Contains(args[0]);
int commandArgs = isCommand ? (args[0] == "users" ? 1 : 2) : 0;

WebApplicationBuilder builder = WebApplication.CreateBuilder([.. args.Skip(commandArgs)]);
ServerOptions options = builder.Configuration.GetSection("Server").Get<ServerOptions>() ?? new ServerOptions();
ServerStore store = new(options.DatabasePath);

if (isCommand)
{
    return Commands.Run(args[0], args.Length > 1 ? Passwords.NormalizeEmail(args[1]) : null, store);
}

WebApplication app = ServerApp.Build(builder, options, store);
Log.Started(app.Logger, options.DatabasePath, options.AllowSignup);
await app.RunAsync();
return 0;
