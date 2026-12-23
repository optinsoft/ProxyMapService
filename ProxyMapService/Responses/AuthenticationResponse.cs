namespace ProxyMapService.Responses
{
#pragma warning disable IDE1006 // Naming Styles
    public class AuthenticationResponse
    {
        public required bool required { get; set; }
        public required bool verify { get; set; }
        public required bool setAuthentication { get; set; }
        public required bool removeAuthentication { get; set; }
        public required bool parseUsernameParameters { get; set; }
        public required string username { get; set; }
        /// <summary>"${ENV_VARIABLE}" placeholder or "***".</summary>
        public required string password { get; set; }
        public required int usernameParametersCount { get; set; }
    }
#pragma warning restore IDE1006 // Naming Styles
}
