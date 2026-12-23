using Microsoft.Extensions.Configuration;
using ProxyMapService.Proxy.Configurations;
using ProxyMapService.Utils;

namespace ProxyMapService.Tests
{
    public class EnvironmentVariableExpanderTests : IDisposable
    {
        private const string TestVariable = "PMS_TEST_SECRET";

        public EnvironmentVariableExpanderTests()
        {
            Environment.SetEnvironmentVariable(TestVariable, "s3cr3t-value");

            // Configuration models expand via the ambient IValueExpander access point;
            // register the real implementation the same way Program.cs does.
            ValueExpander.Instance = new EnvironmentVariableExpander();
        }

        public void Dispose()
        {
            Environment.SetEnvironmentVariable(TestVariable, null);
        }

        [Fact]
        public void Expand_ReplacesPlaceholderWithEnvironmentVariable()
        {
            Assert.Equal("Bearer s3cr3t-value", EnvironmentVariableExpander.Instance.Expand("Bearer ${" + TestVariable + "}"));
        }

        [Fact]
        public void Expand_UnsetVariableIsLeftAsIs()
        {
            Assert.Equal("${PMS_TEST_UNDEFINED_VARIABLE}", EnvironmentVariableExpander.Instance.Expand("${PMS_TEST_UNDEFINED_VARIABLE}"));
        }

        [Fact]
        public void Expand_EscapedPlaceholderStaysLiteral()
        {
            Assert.Equal("${" + TestVariable + "}", EnvironmentVariableExpander.Instance.Expand("$${" + TestVariable + "}"));
        }

        [Fact]
        public void Expand_HandlesNullAndPlainStrings()
        {
            Assert.Null(EnvironmentVariableExpander.Instance.Expand(null));
            Assert.Equal("plain", EnvironmentVariableExpander.Instance.Expand("plain"));
            Assert.Equal("", EnvironmentVariableExpander.Instance.Expand(""));
        }

        [Fact]
        public void Expand_MultiplePlaceholdersInOneValue()
        {
            var placeholder = "${" + TestVariable + "}";
            Assert.Equal(
                "a-s3cr3t-value-b-s3cr3t-value-c",
                EnvironmentVariableExpander.Instance.Expand($"a-{placeholder}-b-{placeholder}-c"));
        }

        [Fact]
        public void Configuration_BindsAuthenticationPasswordWithExpansion()
        {
            var configuration = BuildConfiguration("{ \"Authentication\": { \"Username\": \"user\", \"Password\": \"${" + TestVariable + "}\" } }");
            var authentication = configuration.GetSection("Authentication").Get<Authentication>();
            Assert.NotNull(authentication);
            Assert.Equal("s3cr3t-value", authentication.Password);
        }

        [Fact]
        public void Configuration_BindsProxyServerPasswordWithExpansion()
        {
            var configuration = BuildConfiguration(
                "{ \"ProxyServer\": { \"Host\": \"proxy.example.com\", \"Port\": 3128, \"Username\": \"${" + TestVariable + "}\", \"Password\": \"${" + TestVariable + "}\" } }");
            var proxyServer = configuration.GetSection("ProxyServer").Get<ProxyServer>();
            Assert.NotNull(proxyServer);
            Assert.Equal("s3cr3t-value", proxyServer.Username);
            Assert.Equal("s3cr3t-value", proxyServer.Password);
        }

        [Fact]
        public void Configuration_BindsCertificatePasswordWithExpansion()
        {
            var configuration = BuildConfiguration(
                "{ \"Certificate\": { \"Path\": \"/tmp/cert.p12\", \"Password\": \"${" + TestVariable + "}\" } }");
            var certificate = configuration.GetSection("Certificate").Get<SslCertificateConfig>();
            Assert.NotNull(certificate);
            Assert.Equal("s3cr3t-value", certificate.Password);
        }

        [Fact]
        public void Configuration_BindsWireGuardKeysWithExpansion()
        {
            var configuration = BuildConfiguration(
                "{ \"Tunnel\": { \"Endpoint\": \"vpn.example.com:51820\", \"ClientAddress\": \"10.8.0.2\", \"ClientPrivateKey\": \"${" + TestVariable + "}\", \"ServerPublicKey\": \"${" + TestVariable + "}\" } }");
            var tunnel = configuration.GetSection("Tunnel").Get<WireGuardConfig>();
            Assert.NotNull(tunnel);
            Assert.Equal("s3cr3t-value", tunnel.ClientPrivateKey);
            Assert.Equal("s3cr3t-value", tunnel.ServerPublicKey);
        }

        [Fact]
        public void Configuration_MissingVariableKeepsPlaceholder()
        {
            var configuration = BuildConfiguration("{ \"Authentication\": { \"Password\": \"${PMS_TEST_UNDEFINED_VARIABLE}\" } }");
            var authentication = configuration.GetSection("Authentication").Get<Authentication>();
            Assert.NotNull(authentication);
            Assert.Equal("${PMS_TEST_UNDEFINED_VARIABLE}", authentication.Password);
        }

        private static IConfiguration BuildConfiguration(string json)
        {
            var builder = new ConfigurationBuilder();
            builder.AddJsonStream(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)));
            return builder.Build();
        }
    }
}
