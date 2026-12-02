using System.Collections.Generic;
using System.Data;
using System.Data.Common;

using Dapper;

using HandStack.Data.ExtensionMethod;

namespace dbclient.NativeParameters
{
    public class ProviderDynamicParameters : DynamicParameters, SqlMapper.IDynamicParameters
    {
        private readonly HashSet<string> maxSizeParameters = [];

        public new void Add(string name, object? value, DbType? dbType, ParameterDirection? direction, int? size)
        {
            Add(name, value, dbType, direction, size, null, null);
        }

        public new void Add(string name, object? value = null, DbType? dbType = null, ParameterDirection? direction = null, int? size = null, byte? precision = null, byte? scale = null)
        {
            var parameterName = name.Length > 0 && name[0] is '@' or ':' or '?' ? name.Substring(1) : name;
            if (size == -1)
            {
                maxSizeParameters.Add(parameterName);
            }
            else
            {
                maxSizeParameters.Remove(parameterName);
            }

            base.Add(name, value, dbType, direction, size == -1 ? 0 : size, precision, scale);
        }

        void SqlMapper.IDynamicParameters.AddParameters(IDbCommand command, SqlMapper.Identity identity)
        {
            base.AddParameters(command, identity);
            foreach (DbParameter parameter in command.Parameters)
            {
                var name = parameter.ParameterName;
                var parameterName = name.Length > 0 && name[0] is '@' or ':' or '?' ? name.Substring(1) : name;
                if (maxSizeParameters.Contains(parameterName))
                {
                    parameter.SetParameterSize(-1);
                }
            }
        }
    }
}
