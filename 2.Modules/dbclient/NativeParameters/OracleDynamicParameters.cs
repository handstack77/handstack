using System;
using System.Collections.Generic;
using System.Data;
using System.Text;

using Dapper;

using dbclient.Profiler;

using HandStack.Data.ExtensionMethod;

using Oracle.ManagedDataAccess.Client;
using Oracle.ManagedDataAccess.Types;

namespace dbclient.NativeParameters
{
    public class OracleDynamicParameters : SqlMapper.IDynamicParameters
    {
        public readonly DynamicParameters dynamicParameters = new();
        public readonly List<OracleParameter> oracleParameters = [];

        public void Add(string name, object? value = null, OracleDbType oracleDbType = OracleDbType.Varchar2, ParameterDirection direction = ParameterDirection.Input, int? size = null)
        {
            var oracleParameter = new OracleParameter(name, oracleDbType)
            {
                Value = value,
                Direction = direction
            };
            oracleParameter.SetParameterSize(size);
            oracleParameters.Add(oracleParameter);
        }

        public void AddParameters(IDbCommand command, SqlMapper.Identity identity)
        {
            ((SqlMapper.IDynamicParameters)dynamicParameters).AddParameters(command, identity);

            dynamic? dynamicCommand = command as OracleCommand;
            dynamicCommand ??= command as ProfilerDbCommand;

            dynamicCommand?.Parameters.AddRange(oracleParameters.ToArray());
        }
    }

    public class OracleClobParameter(object? value) : SqlMapper.ICustomQueryParameter
    {
        private readonly string? value = value?.ToString();

        public void AddParameter(IDbCommand command, string name)
        {
            ArgumentNullException.ThrowIfNull(command);

            var clob = new OracleClob(command.Connection as OracleConnection);
            var param = new OracleParameter(name, OracleDbType.Clob);
            if (!string.IsNullOrWhiteSpace(value))
            {
                var bytes = Encoding.Unicode.GetBytes(value);
                var length = bytes.Length;

                var pos = 0;
                var chunkSize = 1024;

                while (pos < length)
                {
                    chunkSize = chunkSize > (length - pos) ? _ = length - pos : chunkSize;
                    clob.Write(bytes, pos, chunkSize);
                    pos += chunkSize;
                }

                param.Value = clob;
            }

            command.Parameters.Add(param);
        }

        public OracleClob GetClobValue(IDbConnection? connection)
        {
            var clob = new OracleClob(connection as OracleConnection);
            if (!string.IsNullOrWhiteSpace(value))
            {
                var bytes = Encoding.Unicode.GetBytes(value);
                var length = bytes.Length;

                var pos = 0;
                var chunkSize = 1024;

                while (pos < length)
                {
                    chunkSize = chunkSize > (length - pos) ? _ = length - pos : chunkSize;
                    clob.Write(bytes, pos, chunkSize);
                    pos += chunkSize;
                }
            }

            return clob;
        }
    }
}

