// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See License.txt in the project root for license information.

using System;
using System.Collections.Concurrent;
using Kusto.Data.Common;
using Kusto.Ingest;
using Microsoft.Azure.WebJobs.Extensions.Kusto.Tests.Common;
using Microsoft.Azure.WebJobs.Host.Config;
using Microsoft.Azure.WebJobs.Kusto;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Microsoft.Azure.WebJobs.Extensions.Kusto.Tests.Config
{
    public class KustoConfigurationTests : IDisposable
    {
        private static readonly IConfiguration _baseConfig = KustoTestHelper.BuildConfiguration();
        private readonly ILogger _logger = new LoggerFactory().CreateLogger<KustoConfigurationTests>();

        [Fact]
        public void ConfigurationCachesClients()
        {
            // Given
            KustoExtensionConfigProvider kustoExtensionConfigProvider = InitializeCreatesClients();
            var attribute = new KustoAttribute("unittestdb")
            {
                TableName = "Items"
            };
            // When
            _ = kustoExtensionConfigProvider.CreateIngestionContext(attribute);
            _ = kustoExtensionConfigProvider.CreateIngestionContext(attribute);
            var asyncBuilder = new KustoAsyncCollectorBuilder<KustoOpenType>(this._logger, kustoExtensionConfigProvider);
            // Then
            Assert.NotNull(asyncBuilder);
            Assert.Single(kustoExtensionConfigProvider.IngestClientCache);
            // Given
            var queryAttribute = new KustoAttribute("unittestdb")
            {
                TableName = "Items",
                KqlCommand = "Storms | take 10"
            };
            // When
            _ = kustoExtensionConfigProvider.CreateQueryContext(queryAttribute);
            _ = kustoExtensionConfigProvider.CreateQueryContext(queryAttribute);
            var asyncQueryClientBuilder = new KustoAsyncCollectorBuilder<KustoOpenType>(this._logger, kustoExtensionConfigProvider);
            // Then
            Assert.NotNull(asyncQueryClientBuilder);
            Assert.Single(kustoExtensionConfigProvider.QueryClientCache);
        }
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void IngestClientIsCachedPerConfiguration(bool systemFirst)
        {
            var factory = new RecordingClientFactory();
            var provider = new KustoExtensionConfigProvider(_baseConfig, NullLoggerFactory.Instance, factory);
            KustoAttribute systemAttribute = IngestAttribute(SystemIdentity);
            KustoAttribute userAttribute = IngestAttribute(UserIdentity);

            IKustoIngestClient first = provider.GetIngestClient(systemFirst ? systemAttribute : userAttribute);
            IKustoIngestClient second = provider.GetIngestClient(systemFirst ? userAttribute : systemAttribute);

            Assert.NotSame(first, second);
            Assert.Equal(2, provider.IngestClientCache.Count);
            Assert.Equal(SystemIdentity, factory.IdentityOf(provider.GetIngestClient(systemAttribute)));
            Assert.Equal(UserIdentity, factory.IdentityOf(provider.GetIngestClient(userAttribute)));
            Assert.Equal(2, factory.CreatedCount);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void QueryClientIsCachedPerConfiguration(bool systemFirst)
        {
            var factory = new RecordingClientFactory();
            var provider = new KustoExtensionConfigProvider(_baseConfig, NullLoggerFactory.Instance, factory);
            KustoAttribute systemAttribute = QueryAttribute(SystemIdentity, "Storms | take 10");
            KustoAttribute userAttribute = QueryAttribute(UserIdentity, "Storms | take 10");

            ICslQueryProvider first = provider.GetQueryClient(systemFirst ? systemAttribute : userAttribute);
            ICslQueryProvider second = provider.GetQueryClient(systemFirst ? userAttribute : systemAttribute);

            Assert.NotSame(first, second);
            Assert.Equal(2, provider.QueryClientCache.Count);
            Assert.Equal(SystemIdentity, factory.IdentityOf(provider.GetQueryClient(systemAttribute)));
            Assert.Equal(UserIdentity, factory.IdentityOf(provider.GetQueryClient(userAttribute)));
            Assert.Equal(2, factory.CreatedCount);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AdminClientIsCachedPerConfiguration(bool systemFirst)
        {
            var factory = new RecordingClientFactory();
            var provider = new KustoExtensionConfigProvider(_baseConfig, NullLoggerFactory.Instance, factory);
            KustoAttribute systemAttribute = QueryAttribute(SystemIdentity, ".show tables");
            KustoAttribute userAttribute = QueryAttribute(UserIdentity, ".show tables");

            ICslAdminProvider first = provider.GetAdminClient(systemFirst ? systemAttribute : userAttribute);
            ICslAdminProvider second = provider.GetAdminClient(systemFirst ? userAttribute : systemAttribute);

            Assert.NotSame(first, second);
            Assert.Equal(2, provider.AdminClientCache.Count);
            Assert.Equal(SystemIdentity, factory.IdentityOf(provider.GetAdminClient(systemAttribute)));
            Assert.Equal(UserIdentity, factory.IdentityOf(provider.GetAdminClient(userAttribute)));
            Assert.Equal(2, factory.CreatedCount);
        }

        [Fact]
        public void ClientIsCachedSeparatelyWithAndWithoutIdentity()
        {
            var factory = new RecordingClientFactory();
            var provider = new KustoExtensionConfigProvider(_baseConfig, NullLoggerFactory.Instance, factory);

            ICslQueryProvider withIdentity = provider.GetQueryClient(QueryAttribute(SystemIdentity, "Storms | take 10"));
            ICslQueryProvider withoutIdentity = provider.GetQueryClient(QueryAttribute(null, "Storms | take 10"));

            Assert.NotSame(withIdentity, withoutIdentity);
            Assert.Null(factory.IdentityOf(withoutIdentity));
        }

        [Fact]
        public void FailsWhenConnectionStringIsNotResolvable()
        {
            // Given
            KustoExtensionConfigProvider kustoExtensionConfigProvider = InitializeCreatesClients();
            var invalidAttribute = new KustoAttribute("unittestdb")
            {
                TableName = "Items",
                Connection = "InvalidConnectionString"
            };
            Exception functionIndexingException = Record.Exception(() => kustoExtensionConfigProvider.ValidateConnection(invalidAttribute, typeof(KustoAttribute)));
            string parameterNullException = functionIndexingException.GetBaseException().Message;
            Assert.Equal("Parameter KustoAttribute.Connection should be passed as an environment variable. This value resolved to null", parameterNullException);
        }

        private static KustoExtensionConfigProvider InitializeCreatesClients()
        {
            var nameResolver = new KustoNameResolver();
            var mockIngestionClient = new Mock<IKustoIngestClient>(MockBehavior.Strict);
            var ingestClientFactory = new MockClientFactory(mockIngestionClient.Object);

            var kustoExtensionConfigProvider = new KustoExtensionConfigProvider(_baseConfig, NullLoggerFactory.Instance, ingestClientFactory);
            kustoExtensionConfigProvider.IngestClientCache.Clear();
            kustoExtensionConfigProvider.QueryClientCache.Clear();
            ExtensionConfigContext context = KustoTestHelper.CreateExtensionConfigContext(nameResolver);
            // Should Initialize and register the validators and should not throw an error
            kustoExtensionConfigProvider.Initialize(context);
            // Then
            Assert.NotNull(kustoExtensionConfigProvider);
            return kustoExtensionConfigProvider;
        }
        public void Dispose()
        {
            GC.SuppressFinalize(this);
        }

        private const string SystemIdentity = "system";
        private const string UserIdentity = "00000000-0000-0000-0000-000000000001";

        private static KustoAttribute IngestAttribute(string managedIdentity)
        {
            return new("unittestdb") { TableName = "Items", ManagedServiceIdentity = managedIdentity };
        }

        private static KustoAttribute QueryAttribute(string managedIdentity, string kqlCommand)
        {
            return new("unittestdb") { KqlCommand = kqlCommand, ManagedServiceIdentity = managedIdentity };
        }

        /// <summary>Creates a distinct client per call and remembers the managed identity it was created with.</summary>
        private sealed class RecordingClientFactory : IKustoClientFactory
        {
            private readonly ConcurrentDictionary<object, string> _identities = new();

            public int CreatedCount => this._identities.Count;

            public string IdentityOf(object client)
            {
                return this._identities[client];
            }

            public IKustoIngestClient IngestClientFactory(string engineConnectionString, string managedIdentity, string runtimeName, string ingestionType, ILogger logger)
            {
                return this.Record(new Mock<IKustoIngestClient>().Object, managedIdentity);
            }

            public ICslQueryProvider QueryProviderFactory(string engineConnectionString, string managedIdentity, string runtimeName, ILogger logger)
            {
                return this.Record(new Mock<ICslQueryProvider>().Object, managedIdentity);
            }

            public ICslAdminProvider AdminProviderFactory(string engineConnectionString, string managedIdentity, string runtimeName, ILogger logger)
            {
                return this.Record(new Mock<ICslAdminProvider>().Object, managedIdentity);
            }

            private T Record<T>(T client, string managedIdentity)
            {
                this._identities[client] = managedIdentity;
                return client;
            }
        }
    }
}