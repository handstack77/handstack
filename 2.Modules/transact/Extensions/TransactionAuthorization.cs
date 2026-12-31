using System;
using System.Collections.Generic;
using System.Linq;

using HandStack.Web.Entity;
using HandStack.Web.Extensions;
using HandStack.Web.MessageContract.DataObject;

namespace transact.Extensions
{
    public static class TransactionAuthorization
    {
        /// <summary>
        /// 로그인 사용자의 BearerToken이 거래 계약의 Roles, Policys, TransactionTokens 조건을 만족하는지 판정합니다.
        /// 계약에 지정한 조건만 평가하며, 지정한 Roles와 Policys가 모두 맞지 않으면 TransactionToken이 일치해야 허용합니다.
        /// </summary>
        public static bool IsAllowed(TransactionInfo transactionInfo, BearerToken bearerToken, string? transactionToken)
        {
            ArgumentNullException.ThrowIfNull(transactionInfo);
            ArgumentNullException.ThrowIfNull(bearerToken);

            var hasRoles = IsMethodEnabled(transactionInfo, "Role") == true && transactionInfo.Roles?.Count > 0;
            var hasPolicys = IsMethodEnabled(transactionInfo, "Policy") == true && transactionInfo.Policys?.Count > 0;
            if (hasRoles == false && hasPolicys == false)
            {
                return true;
            }

            return (hasRoles == true && IsRoleMatched(transactionInfo.Roles!, bearerToken.Policy.Roles) == true)
                || (hasPolicys == true && IsPolicyMatched(transactionInfo.Policys!, bearerToken.Policy.Claims) == true)
                || (IsMethodEnabled(transactionInfo, "TransactionToken") == true && IsTransactionTokenMatched(transactionInfo, transactionToken) == true);
        }

        private static bool IsMethodEnabled(TransactionInfo transactionInfo, string method)
        {
            var methods = transactionInfo.AuthorizeMethod;
            return methods == null || methods.Count == 0 || methods.Contains(method) == true;
        }

        private static bool IsRoleMatched(List<string> allowRoles, List<string> userRoles)
        {
            var transactionMinRoleValue = Role.User.GetRoleValue(allowRoles, true);
            return userRoles.Any(userRole => allowRoles.Contains(userRole) == true
                || (Enum.TryParse<Role>(userRole, out var parsedUserRole) == true && (int)parsedUserRole <= transactionMinRoleValue));
        }

        private static bool IsPolicyMatched(Dictionary<string, List<string>> allowPolicys, Dictionary<string, string> userClaims)
        {
            return userClaims.Any(claim => allowPolicys.TryGetValue(claim.Key, out var allowClaims) == true
                && (allowClaims == null || allowClaims.Contains(claim.Value) == true));
        }

        private static bool IsTransactionTokenMatched(TransactionInfo transactionInfo, string? transactionToken)
        {
            return string.IsNullOrWhiteSpace(transactionToken) == false && transactionInfo.TransactionTokens?.Contains(transactionToken) == true;
        }
    }
}
