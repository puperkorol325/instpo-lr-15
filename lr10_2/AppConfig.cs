namespace lr10_2
{
    public class AppConfig
    {
        public string[] ListenUrls { get; set; } = new[] { "http://localhost:5000/" };
        public string LogLevel { get; set; } = "Information"; // Debug, Information, Warning, Error
        public string LogFilePath { get; set; } = "logs/app.log";
        public string JwtSecret { get; set; } = "YourSuperSecretKeyForJWTAuthentication2025!";
        public string JwtIssuer { get; set; } = "TaskApiServer";
        public string JwtAudience { get; set; } = "TaskApiClient";
        public int JwtExpirationMinutes { get; set; } = 60;
    }
}