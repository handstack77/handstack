using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SQLite;

using HandStack.Core.ExtensionMethod;
using HandStack.Core.Helpers;
using HandStack.Data.Client;
using HandStack.Web.Extensions;
using HandStack.Web.MessageContract.DataObject;

namespace HDS.Function.ACC
{
    public class ACC000
    {
        public DataSet? GF01(List<DynamicParameter> dynamicParameters, DataContext dataContext)
        {
            var tokenUserID = dynamicParameters.Value("#UserID").ToStringSafe();
            var isSignedIn = string.IsNullOrWhiteSpace(tokenUserID) == false;
            var actorID = isSignedIn ? tokenUserID : dynamicParameters.Value("ActorID").ToStringSafe();

            using var client = new SQLiteClient(dataContext.connectionString);
            var user = FindUser(client, actorID);

            var actor = new DataTableHelper();
            actor.AddColumn("ActorID", typeof(string));
            actor.AddColumn("ActorName", typeof(string));
            actor.AddColumn("RoleName", typeof(string));
            actor.AddColumn("SignedInYN", typeof(string));
            actor.NewRow();
            actor.SetValue(0, 0, user["UserID"].ToStringSafe());
            actor.SetValue(0, 1, user["UserName"].ToStringSafe());
            actor.SetValue(0, 2, user["RoleName"].ToStringSafe());
            actor.SetValue(0, 3, isSignedIn ? "Y" : "N");

            var result = new DataSet();
            result.Tables.Add(actor.GetDataTable());
            return result;
        }

        private static DataRow FindUser(SQLiteClient client, string userID)
        {
            const string sql = "SELECT U.UserID, U.UserName, U.RoleName FROM ACC_User U WHERE U.UserID = @UserID";
            var parameters = new List<SQLiteParameter>()
            {
                client.CreateParameter(DbType.String, "@UserID", userID)!
            };
            using var dataSet = client.ExecuteDataSet(sql, parameters, CommandType.Text);
            if (dataSet == null || dataSet.Tables.Count == 0 || dataSet.Tables[0].Rows.Count == 0)
            {
                throw new InvalidOperationException("회계 담당자로 등록된 사용자만 처리할 수 있습니다. 담당자를 선택하세요");
            }

            return dataSet.Tables[0].Rows[0];
        }
    }
}
