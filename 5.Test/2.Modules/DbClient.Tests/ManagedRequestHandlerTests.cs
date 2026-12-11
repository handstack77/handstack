using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using dbclient.Entity;
using dbclient.Events;
using dbclient.Extensions;

using HandStack.Core.ExtensionMethod;
using HandStack.Web.MessageContract.Message;

using Serilog;

using Xunit;

namespace DbClient.Tests
{
    public class ManagedRequestHandlerTests
    {
        private const string PlainConnectionString = "Data Source=localhost;Initial Catalog=Sample;User ID=sample;Password=placeholder;";

        private static string NewApplicationID() => "T" + Guid.NewGuid().ToString("N")[..12];

        private static string Encrypt(string plain, string hostName, bool tamperHash = false)
        {
            var keyText = "unit-test-key";
            var keyBase64 = keyText.EncodeBase64();
            var aesKey = keyText.PadRight(32, '0').SubstringSafe(0, 32);
            var encrypt = plain.EncryptAES(aesKey);
            var hash = $"{encrypt}.{keyBase64}.{hostName}".ToSHA256();
            if (tamperHash)
            {
                hash = "0" + hash[1..];
            }

            return $"{encrypt}.{keyBase64}.{hostName}.{hash}";
        }

        private static async Task<object?> AddDataSource(string applicationID, string dataSourceID, string connectionString, bool isEncryption)
        {
            var arguments = new Dictionary<string, object>
            {
                ["applicationID"] = applicationID,
                ["projectID"] = "*",
                ["dataSourceID"] = dataSourceID,
                ["isolationLevel"] = "ReadCommitted",
                ["dataProvider"] = "SqlServer",
                ["connectionString"] = connectionString,
                ["isEncryption"] = isEncryption ? "Y" : "N",
                ["tanantPattern"] = "",
                ["tanantValue"] = ""
            };

            var mediatorRequest = new MediatorRequest
            {
                Parameters = new Dictionary<string, object?>
                {
                    ["Method"] = "AddModuleDataSource",
                    ["Arguments"] = arguments
                }
            };

            var handler = new ManagedRequestHandler(Log.Logger);
            var response = await handler.Handle(new ManagedRequest(mediatorRequest), CancellationToken.None);
            return response;
        }

        private static DataSourceMap? Find(string applicationID, string dataSourceID)
        {
            var key = new DataSourceTanantKey { ApplicationID = applicationID, DataSourceID = dataSourceID, TanantPattern = "", TanantValue = "" };
            lock (DatabaseMapper.DataSourceMappings)
            {
                return DatabaseMapper.DataSourceMappings.TryGetValue(key, out var map) ? map : null;
            }
        }

        private static void Cleanup(string applicationID)
        {
            lock (DatabaseMapper.DataSourceMappings)
            {
                foreach (var key in DatabaseMapper.DataSourceMappings.Keys.Where(item => item.ApplicationID == applicationID).ToList())
                {
                    DatabaseMapper.DataSourceMappings.Remove(key);
                }
            }
        }

        private static DateTime ReadExpiryTime(string applicationID, string dataSourceID)
        {
            var dictionaryField = DatabaseMapper.DataSourceMappings.GetType().GetField("dictionary", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(dictionaryField);

            var entries = (IDictionary)dictionaryField!.GetValue(DatabaseMapper.DataSourceMappings)!;
            foreach (DictionaryEntry entry in entries)
            {
                var key = (DataSourceTanantKey)entry.Key;
                if (key.ApplicationID == applicationID && key.DataSourceID == dataSourceID)
                {
                    var valueTuple = entry.Value!;
                    return (DateTime)valueTuple.GetType().GetField("Item2")!.GetValue(valueTuple)!;
                }
            }

            throw new InvalidOperationException("등록된 데이터 원본을 찾을 수 없음");
        }

        [Fact]
        public async Task EncryptedConnectionStringIsStoredDecrypted()
        {
            var applicationID = NewApplicationID();
            try
            {
                var response = await AddDataSource(applicationID, "DS01", Encrypt(PlainConnectionString, "host01"), true);

                Assert.Null(response);
                var map = Find(applicationID, "DS01");
                Assert.NotNull(map);
                Assert.Equal(PlainConnectionString, map!.ConnectionString);
            }
            finally
            {
                Cleanup(applicationID);
            }
        }

        [Fact]
        public async Task PlainConnectionStringIsStoredAsIs()
        {
            var applicationID = NewApplicationID();
            try
            {
                var response = await AddDataSource(applicationID, "DS01", PlainConnectionString, false);

                Assert.Null(response);
                Assert.Equal(PlainConnectionString, Find(applicationID, "DS01")!.ConnectionString);
            }
            finally
            {
                Cleanup(applicationID);
            }
        }

        [Fact]
        public async Task RuntimeAddedDataSourceDoesNotExpireAfterTwoHours()
        {
            var applicationID = NewApplicationID();
            try
            {
                await AddDataSource(applicationID, "DS01", PlainConnectionString, false);

                var expiryTime = ReadExpiryTime(applicationID, "DS01");
                Assert.True(expiryTime > DateTime.Now.AddDays(365), $"만료 시각이 너무 가까움: {expiryTime:O}");
            }
            finally
            {
                Cleanup(applicationID);
            }
        }

        [Fact]
        public async Task DecryptionFailureIsRejectedAndKeepsExistingDataSource()
        {
            var applicationID = NewApplicationID();
            try
            {
                await AddDataSource(applicationID, "DS01", PlainConnectionString, false);

                var response = await AddDataSource(applicationID, "DS01", Encrypt("Data Source=other;", "host01", tamperHash: true), true);

                Assert.Equal("AddModuleDataSource 오류, 연결 문자열 복호화 실패", response);
                var map = Find(applicationID, "DS01");
                Assert.NotNull(map);
                Assert.Equal(PlainConnectionString, map!.ConnectionString);
            }
            finally
            {
                Cleanup(applicationID);
            }
        }
    }
}
