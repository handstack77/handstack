using System.CommandLine;
using System.CommandLine.Help;

using dbplatform.Services;

namespace dbplatform.Commands;

internal static class DockerCommands
{
    private const string PasswordEnvironmentVariable = "DBP_PASSWORD";

    private static readonly Option<string> RootOption = new("--root")
    {
        Description = "사업자 관리 파일(.env, compose.yml, metadata.json, backups)을 저장할 루트 경로입니다. 생략하면 %HANDSTACK_HOME%/data/dbp를 사용합니다.",
        Recursive = true
    };

    public static Command Build(TenantService tenantService)
    {
        var tenant = new Command("docker", "데이터베이스 서비스를 관리합니다.");
        tenant.Aliases.Add("d");
        AddCommandHelp(tenant);
        tenant.Options.Add(RootOption);

        tenant.Subcommands.Add(BuildCreateCommand(tenantService));
        tenant.Subcommands.Add(BuildLifecycleCommand("start", "데이터베이스 서비스를 시작합니다.", tenantService.StartAsync));
        tenant.Subcommands.Add(BuildLifecycleCommand("stop", "데이터베이스 서비스를 중지합니다.", tenantService.StopAsync));
        tenant.Subcommands.Add(BuildLifecycleCommand("restart", "데이터베이스 서비스를 재시작합니다.", tenantService.RestartAsync));
        tenant.Subcommands.Add(BuildLifecycleCommand("status", "Docker Compose 상태를 표시합니다.", tenantService.StatusAsync));
        tenant.Subcommands.Add(BuildListCommand(tenantService));
        tenant.Subcommands.Add(BuildBackupCommand(tenantService));
        tenant.Subcommands.Add(BuildRestoreCommand(tenantService));
        tenant.Subcommands.Add(BuildRemoveCommand(tenantService));

        return tenant;
    }

    private static Command BuildCreateCommand(TenantService tenantService)
    {
        var command = new Command("create", "데이터베이스 서비스를 생성하고 시작합니다.");
        AddCommandHelp(command);
        var tenant = TenantOption();
        var engine = RequiredStringOption("--engine", "데이터베이스 엔진입니다. sqlserver, mysql, mariadb, postgres, oracle 중 하나를 사용합니다.");
        var database = RequiredStringOption("--db", "생성할 데이터베이스 이름입니다.");
        var user = RequiredStringOption("--user", "생성할 데이터베이스 사용자 이름입니다.");
        var password = new Option<string>("--password") { Description = $"데이터베이스 비밀번호입니다. 명령줄 인자는 프로세스 목록에 노출될 수 있으므로 --password-stdin 또는 {PasswordEnvironmentVariable} 환경 변수를 권장합니다." };
        var passwordStdin = new Option<bool>("--password-stdin") { Description = "표준 입력의 첫 줄을 데이터베이스 비밀번호로 사용합니다." };
        var port = new Option<string>("--port") { Description = "호스트에 노출할 포트입니다. 생략하면 엔진 기본 포트를 사용합니다." };
        var bind = new Option<string>("--bind") { Description = "호스트에서 포트를 열 IPv4 주소입니다. 기본값은 127.0.0.1(같은 PC만 접근)이며 모든 인터페이스에 공개하려면 0.0.0.0을 지정합니다." };

        command.Options.Add(tenant);
        command.Options.Add(engine);
        command.Options.Add(database);
        command.Options.Add(user);
        command.Options.Add(password);
        command.Options.Add(passwordStdin);
        command.Options.Add(port);
        command.Options.Add(bind);
        command.SetAction((parseResult, cancellationToken) => ExecuteAsync(parseResult, () =>
            tenantService.CreateAsync(
                RequiredValue(parseResult, tenant),
                RequiredValue(parseResult, engine),
                RequiredValue(parseResult, database),
                RequiredValue(parseResult, user),
                ResolvePassword(parseResult, password, passwordStdin),
                parseResult.GetValue(port),
                parseResult.GetValue(bind),
                cancellationToken)));

        return command;
    }

    private static Command BuildLifecycleCommand(
        string name,
        string description,
        Func<string, CancellationToken, Task<int>> action)
    {
        var command = new Command(name, description);
        AddCommandHelp(command);
        var tenant = TenantOption();

        command.Options.Add(tenant);
        command.SetAction((parseResult, cancellationToken) => ExecuteAsync(parseResult, () =>
            action(RequiredValue(parseResult, tenant), cancellationToken)));

        return command;
    }

    private static Command BuildListCommand(TenantService tenantService)
    {
        var command = new Command("list", "등록된 사업자 목록을 표시합니다.");
        AddCommandHelp(command);
        command.SetAction((parseResult, cancellationToken) => ExecuteAsync(parseResult, () => tenantService.ListAsync(cancellationToken)));
        return command;
    }

    private static Command BuildBackupCommand(TenantService tenantService)
    {
        var command = new Command("backup", "데이터베이스 백업을 생성합니다.");
        AddCommandHelp(command);
        var tenant = TenantOption();
        var output = new Option<string>("--out") { Description = "백업 파일을 저장할 호스트 디렉터리입니다." };

        command.Options.Add(tenant);
        command.Options.Add(output);
        command.SetAction((parseResult, cancellationToken) => ExecuteAsync(parseResult, () =>
            tenantService.BackupAsync(
                RequiredValue(parseResult, tenant),
                parseResult.GetValue(output),
                cancellationToken)));

        return command;
    }

    private static Command BuildRestoreCommand(TenantService tenantService)
    {
        var command = new Command("restore", "데이터베이스 백업을 복구합니다.");
        AddCommandHelp(command);
        var tenant = TenantOption();
        var file = RequiredStringOption("--file", "복구할 백업 파일 경로입니다.");
        var replace = new Option<bool>("--replace") { Description = "기존 데이터베이스를 교체하며 복구합니다." };

        command.Options.Add(tenant);
        command.Options.Add(file);
        command.Options.Add(replace);
        command.SetAction((parseResult, cancellationToken) => ExecuteAsync(parseResult, () =>
            tenantService.RestoreAsync(
                RequiredValue(parseResult, tenant),
                RequiredValue(parseResult, file),
                parseResult.GetValue(replace),
                cancellationToken)));

        return command;
    }

    private static Command BuildRemoveCommand(TenantService tenantService)
    {
        var command = new Command("remove", "사업자 서비스와 관리 파일을 삭제합니다.");
        AddCommandHelp(command);
        var tenant = TenantOption();
        var keepVolume = new Option<bool>("--keep-volume") { Description = "Docker volume은 삭제하지 않고 보존합니다." };

        command.Options.Add(tenant);
        command.Options.Add(keepVolume);
        command.SetAction((parseResult, cancellationToken) => ExecuteAsync(parseResult, () =>
            tenantService.RemoveAsync(
                RequiredValue(parseResult, tenant),
                parseResult.GetValue(keepVolume),
                cancellationToken)));

        return command;
    }

    private static Option<string> TenantOption() => RequiredStringOption("--tenant", "필수. 사업자 ID입니다. 영문 소문자, 숫자, 하이픈만 사용할 수 있습니다.");

    private static Option<string> RequiredStringOption(string name, string description) =>
        new(name) { Description = description.StartsWith("필수.", StringComparison.Ordinal) ? description : $"필수. {description}" };

    private static string RequiredValue(ParseResult parseResult, Option<string> option)
    {
        var value = parseResult.GetValue(option);
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new CliException($"필수 옵션이 누락되었습니다: {option.Name}");
        }

        return value;
    }

    private static string ResolvePassword(ParseResult parseResult, Option<string> password, Option<bool> passwordStdin)
    {
        var passwordValue = parseResult.GetValue(password);
        var useStdin = parseResult.GetValue(passwordStdin);
        if (!string.IsNullOrEmpty(passwordValue) && useStdin)
        {
            throw new CliException("--password 와 --password-stdin 은 함께 사용할 수 없습니다.");
        }

        if (useStdin)
        {
            var line = Console.In.ReadLine();
            if (string.IsNullOrEmpty(line))
            {
                throw new CliException("--password-stdin 으로 비밀번호를 읽지 못했습니다. 표준 입력의 첫 줄에 비밀번호를 전달하세요.");
            }

            return line;
        }

        if (!string.IsNullOrEmpty(passwordValue))
        {
            Console.Error.WriteLine($"경고: --password 는 명령줄 인자로 전달되어 프로세스 목록과 셸 기록에 남을 수 있습니다. --password-stdin 또는 {PasswordEnvironmentVariable} 환경 변수를 사용하세요.");
            return passwordValue;
        }

        var environmentPassword = Environment.GetEnvironmentVariable(PasswordEnvironmentVariable);
        if (!string.IsNullOrEmpty(environmentPassword))
        {
            return environmentPassword;
        }

        throw new CliException($"비밀번호가 필요합니다. --password-stdin, {PasswordEnvironmentVariable} 환경 변수 또는 --password 로 전달하세요.");
    }

    private static void AddCommandHelp(Command command)
    {
        command.Options.Add(new HelpOption("--help", ["-h", "-?"])
        {
            Description = "도움말과 사용법 정보를 표시합니다."
        });
    }

    private static async Task<int> ExecuteAsync(ParseResult parseResult, Func<Task<int>> action)
    {
        try
        {
            TenantService.ConfigureRoot(parseResult.GetValue(RootOption));
            return await action();
        }
        catch (CliException ex)
        {
            Console.Error.WriteLine($"오류: {ex.Message}");
            return ex.ExitCode;
        }
    }
}
