/*
 * Listenarr - Audiobook Management System
 * Copyright (C) 2024-2026 Listenarr Contributors
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU Affero General Public License as published
 * by the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
 * GNU Affero General Public License for more details.
 *
 * You should have received a copy of the GNU Affero General Public License
 * along with this program. If not, see <https://www.gnu.org/licenses/>.
 */
using System.Net;
using Listenarr.Api.Attributes;
using Listenarr.Api.Security;
using Listenarr.Tests.Builders;
using Listenarr.Tests.Common;
using Listenarr.Tests.Mocks.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging.Abstractions;

namespace Listenarr.Tests.Features.Api.Features.Configuration
{
    [Trait("Name", "ConfigurationControllerDownloadClientTests")]
    [Trait("Category", "Configuration")]
    public class ConfigurationControllerDownloadClientTests : BaseTests
    {
        [Fact]
        public async Task TestDownloadClientConfiguration_RemoteCaller_AllowsPrivateHost_AndRedactsSecrets()
        {
            // Given
            var configurationService = new Mock<IConfigurationService>(MockBehavior.Strict);
            var downloadClientGateway = new Mock<IDownloadClientGateway>(MockBehavior.Strict);
            var logger = NullLogger<DownloadClientController>.Instance;

            var testedClient = new DownloadClientConfiguration
            {
                Id = "client-1",
                Name = "NZBGet",
                Type = "nzbget",
                Host = "192.168.1.50",
                Port = 6789,
                Username = "nzb-user",
                Password = "nzb-pass",
                UseSSL = false,
                IsEnabled = true,
                Settings = new Dictionary<string, object>
                {
                    ["apiKey"] = "very-secret-api-key"
                }
            };

            downloadClientGateway
                .Setup(x => x.TestConnectionAsync(It.IsAny<DownloadClientConfiguration>()))
                .ReturnsAsync((true, "Connection successful"));

            var controller = new DownloadClientController(
                configurationService.Object,
                downloadClientGateway.Object,
                logger);

            var httpContext = new DefaultHttpContext();
            httpContext.Connection.RemoteIpAddress = IPAddress.Parse("8.8.8.8");
            httpContext.RequestServices = new ServiceCollection()
                .AddSingleton<IStartupConfigService>(new StartupConfigServiceMock(new StartupConfig { AuthenticationRequired = "false" }))
                .BuildServiceProvider();
            controller.ControllerContext = new ControllerContext { HttpContext = httpContext };

            var request = new DownloadClientConfiguration
            {
                // Keep ID empty so the endpoint does not try to merge from an existing saved config.
                Id = string.Empty,
                Name = "NZBGet",
                Type = "nzbget",
                Host = "192.168.1.50",
                Port = 6789,
                Username = "nzb-user",
                Password = "nzb-pass",
                UseSSL = false,
                IsEnabled = true,
                Settings = new Dictionary<string, object>
                {
                    ["apiKey"] = "very-secret-api-key"
                }
            };

            // When
            var actionResult = await controller.TestDownloadClientConfiguration(request);

            // Then
            var ok = Assert.IsType<OkObjectResult>(actionResult.Result);
            Assert.NotNull(ok.Value);
            var payload = ok.Value!;

            var successProp = payload.GetType().GetProperty("success");
            Assert.NotNull(successProp);
            Assert.True((bool)successProp!.GetValue(payload)!);

            var clientProp = payload.GetType().GetProperty("client");
            Assert.NotNull(clientProp);
            var redactedClient = Assert.IsType<DownloadClientConfiguration>(clientProp!.GetValue(payload));
            Assert.Equal(ApiResponseRedactor.RedactedValue, redactedClient.Username);
            Assert.Equal(ApiResponseRedactor.RedactedValue, redactedClient.Password);
            Assert.True(redactedClient.Settings.TryGetValue("apiKey", out var redactedApiKey));
            Assert.Equal(ApiResponseRedactor.RedactedValue, redactedApiKey?.ToString());

            downloadClientGateway.Verify(
                x => x.TestConnectionAsync(It.Is<DownloadClientConfiguration>(c =>
                    c.Host == "192.168.1.50" && c.Port == 6789)),
                Times.Once);
            configurationService.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task TestDownloadClientConfiguration_PrivateNetworkCaller_DoesNotRedactSecrets()
        {
            // Given
            var configurationService = new Mock<IConfigurationService>(MockBehavior.Strict);
            var downloadClientGateway = new Mock<IDownloadClientGateway>(MockBehavior.Strict);
            var logger = NullLogger<DownloadClientController>.Instance;

            var testedClient = new DownloadClientConfiguration
            {
                Id = "client-2",
                Name = "NZBGet",
                Type = "nzbget",
                Host = "192.168.1.50",
                Port = 6789,
                Username = "nzb-user",
                Password = "nzb-pass",
                UseSSL = false,
                IsEnabled = true,
                Settings = new Dictionary<string, object>
                {
                    ["apiKey"] = "very-secret-api-key"
                }
            };

            downloadClientGateway
                .Setup(x => x.TestConnectionAsync(It.IsAny<DownloadClientConfiguration>()))
                .ReturnsAsync((true, "Connection successful"));

            var controller = new DownloadClientController(
                configurationService.Object,
                downloadClientGateway.Object,
                logger);

            var httpContext = new DefaultHttpContext();
            // Simulate a trusted LAN/Synology-Docker caller.
            httpContext.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.23");
            controller.ControllerContext = new ControllerContext { HttpContext = httpContext };

            var request = new DownloadClientConfiguration
            {
                Id = string.Empty,
                Name = "NZBGet",
                Type = "nzbget",
                Host = "192.168.1.50",
                Port = 6789,
                Username = "nzb-user",
                Password = "nzb-pass",
                UseSSL = false,
                IsEnabled = true,
                Settings = new Dictionary<string, object>
                {
                    ["apiKey"] = "very-secret-api-key"
                }
            };

            // When
            var actionResult = await controller.TestDownloadClientConfiguration(request);

            // Then
            var ok = Assert.IsType<OkObjectResult>(actionResult.Result);
            Assert.NotNull(ok.Value);
            var payload = ok.Value!;

            var successProp = payload.GetType().GetProperty("success");
            Assert.NotNull(successProp);
            Assert.True((bool)successProp!.GetValue(payload)!);

            var clientProp = payload.GetType().GetProperty("client");
            Assert.NotNull(clientProp);
            var returnedClient = Assert.IsType<DownloadClientConfiguration>(clientProp!.GetValue(payload));
            Assert.Equal("nzb-user", returnedClient.Username);
            Assert.Equal("nzb-pass", returnedClient.Password);
            Assert.True(returnedClient.Settings.TryGetValue("apiKey", out var apiKey));
            Assert.Equal("very-secret-api-key", apiKey?.ToString());

            downloadClientGateway.Verify(
                x => x.TestConnectionAsync(It.Is<DownloadClientConfiguration>(c =>
                    c.Host == "192.168.1.50" && c.Port == 6789)),
                Times.Once);
            configurationService.VerifyNoOtherCalls();
        }

        /// <summary>
        /// The same caller as the test above, reported the way a dual-stack listener
        /// actually reports it. Kestrel binds a wildcard endpoint, so an IPv4 peer
        /// arrives as an IPv4-mapped IPv6 address rather than as a bare IPv4 one, and
        /// the redaction gate has to reach the same verdict for both forms.
        /// </summary>
        [Fact]
        public async Task TestDownloadClientConfiguration_PrivateNetworkCallerMappedToIPv6_DoesNotRedactSecrets()
        {
            // Arrange
            var configurationService = new Mock<IConfigurationService>(MockBehavior.Strict);
            var downloadClientGateway = new Mock<IDownloadClientGateway>(MockBehavior.Strict);
            var logger = NullLogger<DownloadClientController>.Instance;

            downloadClientGateway
                .Setup(x => x.TestConnectionAsync(It.IsAny<DownloadClientConfiguration>()))
                .ReturnsAsync((true, "Connection successful"));

            var controller = new DownloadClientController(
                configurationService.Object,
                downloadClientGateway.Object,
                logger);

            var httpContext = new DefaultHttpContext();
            var callerAddress = IPAddress.Parse("172.16.1.23").MapToIPv6();
            Assert.True(callerAddress.IsIPv4MappedToIPv6);
            httpContext.Connection.RemoteIpAddress = callerAddress;
            controller.ControllerContext = new ControllerContext { HttpContext = httpContext };

            var request = new DownloadClientConfiguration
            {
                Id = string.Empty,
                Name = "NZBGet",
                Type = "nzbget",
                Host = "172.16.1.50",
                Port = 6789,
                Username = "nzb-user",
                Password = "nzb-pass",
                UseSSL = false,
                IsEnabled = true,
                Settings = new Dictionary<string, object>
                {
                    ["apiKey"] = "very-secret-api-key"
                }
            };

            // Act
            var actionResult = await controller.TestDownloadClientConfiguration(request);

            // Assert
            var ok = Assert.IsType<OkObjectResult>(actionResult.Result);
            Assert.NotNull(ok.Value);
            var payload = ok.Value!;

            var clientProp = payload.GetType().GetProperty("client");
            Assert.NotNull(clientProp);
            var returnedClient = Assert.IsType<DownloadClientConfiguration>(clientProp!.GetValue(payload));
            Assert.Equal("nzb-user", returnedClient.Username);
            Assert.Equal("nzb-pass", returnedClient.Password);
            Assert.True(returnedClient.Settings.TryGetValue("apiKey", out var apiKey));
            Assert.Equal("very-secret-api-key", apiKey?.ToString());

            configurationService.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task ApiKeyManagementFilter_RemoteCaller_WhenAuthenticationDisabled_ReturnsForbidden()
        {
            // Given
            var httpContext = new DefaultHttpContext();
            httpContext.Connection.RemoteIpAddress = IPAddress.Parse("8.8.8.8");
            var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
            var filterContext = new ActionExecutingContext(
                actionContext,
                new List<IFilterMetadata>(),
                new Dictionary<string, object?>(),
                controller: null);

            var nextWasCalled = false;
            var startupConfigService = Mock.Of<IStartupConfigService>(service =>
                !service.IsAuthenticationRequired());

            // When
            await new RequireApiKeyManagementAccessFilter(startupConfigService).OnActionExecutionAsync(
                filterContext,
                () =>
                {
                    nextWasCalled = true;
                    return Task.FromResult(new ActionExecutedContext(actionContext, new List<IFilterMetadata>(), controller: null));
                });

            // Then
            Assert.False(nextWasCalled);
            var denied = Assert.IsType<ObjectResult>(filterContext.Result);
            Assert.Equal(StatusCodes.Status403Forbidden, denied.StatusCode);
        }

        [Theory]
        [InlineData("100.64.0.1", false)]
        [InlineData("2001:db8::1", false)]
        [InlineData("192.168.0.0", true)]
        [InlineData("10.0.0.0", true)]
        [InlineData("127.0.0.1", true)]
        public async Task ApiKeyManagementFilter_TrustsOnlyPrivateOrLoopbackCallers_WhenAuthenticationDisabled(
            string remoteAddress, bool expectedTrusted)
        {
            // Given
            var httpContext = new DefaultHttpContext();
            httpContext.Connection.RemoteIpAddress = IPAddress.Parse(remoteAddress);
            var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
            var filterContext = new ActionExecutingContext(
                actionContext,
                new List<IFilterMetadata>(),
                new Dictionary<string, object?>(),
                controller: null);

            var nextWasCalled = false;
            var startupConfigService = Mock.Of<IStartupConfigService>(service =>
                !service.IsAuthenticationRequired());

            // When
            await new RequireApiKeyManagementAccessFilter(startupConfigService).OnActionExecutionAsync(
                filterContext,
                () =>
                {
                    nextWasCalled = true;
                    return Task.FromResult(new ActionExecutedContext(actionContext, new List<IFilterMetadata>(), controller: null));
                });

            // Then
            Assert.Equal(expectedTrusted, nextWasCalled);
            if (expectedTrusted)
            {
                Assert.Null(filterContext.Result);
            }
            else
            {
                var denied = Assert.IsType<ObjectResult>(filterContext.Result);
                Assert.Equal(StatusCodes.Status403Forbidden, denied.StatusCode);
            }
        }

        [Theory]
        [InlineData("100.64.0.1", true)]
        [InlineData("0.0.0.0", true)]
        [InlineData("198.18.0.1", true)]
        [InlineData("2001:db8::1", true)]
        [InlineData("192.168.0.0", false)]
        [InlineData("10.0.0.0", false)]
        [InlineData("127.0.0.1", false)]
        [InlineData("::1", false)]
        public void ShouldRedactSecretsForCaller_UsesInboundCallerTrustBoundary(
            string remoteAddress, bool expectedRedaction)
        {
            // Given
            var httpContext = new DefaultHttpContext();
            httpContext.Connection.RemoteIpAddress = IPAddress.Parse(remoteAddress);

            // When
            var shouldRedact = HttpSecurityRequestUtils.ShouldRedactSecretsForCaller(httpContext);

            // Then
            Assert.Equal(expectedRedaction, shouldRedact);
        }

        [Fact]
        public async Task GetApiKey_PrivateNetworkCaller_WhenAuthenticationDisabled_ReturnsApiKey()
        {
            // Given
            var configurationService = new Mock<IConfigurationService>(MockBehavior.Strict);
            var logger = NullLogger<ApiKeyController>.Instance;
            var userService = Mock.Of<IUserService>();

            configurationService
                .Setup(x => x.GetStartupConfigAsync())
                .ReturnsAsync(new StartupConfig { ApiKey = "server-api-key" });

            var controller = new ApiKeyController(
                configurationService.Object,
                userService,
                logger);

            var httpContext = new DefaultHttpContext();
            httpContext.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.23");
            httpContext.RequestServices = new ServiceCollection()
                .AddSingleton<IStartupConfigService>(new StartupConfigServiceMock(new StartupConfig { AuthenticationRequired = "false" }))
                .BuildServiceProvider();
            controller.ControllerContext = new ControllerContext { HttpContext = httpContext };

            // When
            var actionResult = await controller.GetApiKey();

            // Then
            var ok = Assert.IsType<OkObjectResult>(actionResult.Result);
            Assert.NotNull(ok.Value);
            var apiKeyProp = ok.Value!.GetType().GetProperty("apiKey");
            Assert.NotNull(apiKeyProp);
            Assert.Equal("server-api-key", apiKeyProp!.GetValue(ok.Value)?.ToString());
            configurationService.Verify(x => x.GetStartupConfigAsync(), Times.Once);
            configurationService.VerifyNoOtherCalls();
        }
    }
}
