namespace agent.Options
{
    public sealed class UserCredentialOptions
    {
        public string EmailID { get; set; } = "";

        public string Password { get; set; } = "";

        public string PasswordHash { get; set; } = "";

        public string UserName { get; set; } = "";

        public string Roles { get; set; } = "";

        public string ExpiredAt { get; set; } = "";

        public string CreatedAt { get; set; } = "";
    }
}
