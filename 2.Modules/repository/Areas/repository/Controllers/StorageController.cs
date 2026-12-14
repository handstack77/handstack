using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

using HandStack.Core.ExtensionMethod;
using HandStack.Data.Enumeration;
using HandStack.Web;
using HandStack.Web.Common;
using HandStack.Web.Entity;
using HandStack.Web.Extensions;
using HandStack.Web.Helper;
using HandStack.Web.MessageContract.Message;

using Mediator;

using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using repository.Entity;
using repository.Events;
using repository.Extensions;
using repository.Message;
using repository.Services;

using Serilog;

using SkiaSharp;

namespace repository.Controllers
{
    [Area("repository")]
    [Route("[area]/api/[controller]")]
    [ApiController]
    [EnableCors]
    [FileSandbox]
    public class StorageController(ModuleApiClient moduleApiClient, ISequentialIdGenerator sequentialIdGenerator, ILogger logger, IConfiguration configuration, IStorageProviderFactory storageProviderFactory, IMediator mediator) : BaseController
    {
        private static readonly System.Buffers.SearchValues<char> s_myChars = System.Buffers.SearchValues.Create("\r\n");
        private static readonly string[] s_secretRepositoryProperties = ["PhysicalPath", "BlobConnectionString", "GcsCredentialFile", "AwsAccessKey", "AwsSecretKey", "SQLiteConnectionString", "SettingFilePath"];
        private readonly ModuleApiClient moduleApiClient = moduleApiClient;
        private readonly ISequentialIdGenerator sequentialIdGenerator = sequentialIdGenerator;
        private readonly IStorageProviderFactory storageProviderFactory = storageProviderFactory;
        private readonly IMediator mediator = mediator;

        private ILogger logger { get; } = logger;

        private IConfiguration configuration { get; } = configuration;

        [HttpGet("[action]")]
        public string? GetClientIP()
        {
            return HttpContext.GetRemoteIpAddress();
        }

        [HttpGet("[action]")]
        public async Task<ActionResult> Refresh(string changeType, string filePath)
        {
            _ = NotFound();
            ActionResult result;
            if (HttpContext.IsAllowAuthorization() == false)
            {
                result = BadRequest();
            }
            else
            {
                try
                {
                    var actionResult = await mediator.Send(new StorageRefreshRequest(changeType, filePath));
                    result = Content(JsonConvert.SerializeObject(actionResult), "application/json");
                }
                catch (Exception exception)
                {
                    var exceptionText = exception.ToMessage();
                    logger.Error("[{LogCategory}] " + exceptionText, "Storage/Refresh");

                    result = StatusCode(StatusCodes.Status500InternalServerError, exception.ToMessage());
                }
            }

            return result;
        }

        [HttpGet("[action]")]
        public async Task<ActionResult> ActionHandler()
        {
            _ = Ok();
            var jsonContentResult = new JsonContentResult
            {
                Result = false
            };

            var action = Request.Query["Action"].ToString();

            var result = action switch
            {
                "GetItem" => await GetItem(jsonContentResult),
                "GetItems" => await GetItems(jsonContentResult),
                "UpdateDependencyID" => await UpdateDependencyID(jsonContentResult),
                "UpdateFileName" => await UpdateFileName(jsonContentResult),
                _ => NotFound(),
            };
            Response.Headers.AccessControlExposeHeaders = "FileModelType, FileResult";
            Response.Headers["FileModelType"] = "JsonContentResult";
            Response.Headers["FileResult"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(jsonContentResult)));
            return result;
        }

        private async Task<ActionResult> UpdateDependencyID(JsonContentResult jsonContentResult)
        {
            _ = BadRequest();
            var applicationID = Request.Query["ApplicationID"].ToString();
            var repositoryID = Request.Query["RepositoryID"].ToString();
            var sourceDependencyID = Request.Query["SourceDependencyID"].ToString();
            var targetDependencyID = Request.Query["TargetDependencyID"].ToString();
            var businessID = string.IsNullOrWhiteSpace(Request.Query["BusinessID"]) ? "0" : Request.Query["BusinessID"].ToString();

            if (string.IsNullOrWhiteSpace(repositoryID) || string.IsNullOrWhiteSpace(sourceDependencyID) || string.IsNullOrWhiteSpace(targetDependencyID))
            {
                var message = $"UpdateDependencyID 요청 정보가 유효하지 않습니다, repositoryID: {repositoryID}, sourceDependencyID: {sourceDependencyID}, targetDependencyID: {targetDependencyID}";
                jsonContentResult.Message = message;
                return Content(JsonConvert.SerializeObject(jsonContentResult), "application/json");
            }

            var repository = moduleApiClient.GetRepository(applicationID, repositoryID);
            if (repository == null)
            {
                jsonContentResult.Message = "UpdateDependencyID RepositoryID 요청 정보 확인 필요";
                return Content(JsonConvert.SerializeObject(jsonContentResult), "application/json");
            }

            List<RepositoryItems>? items;
            if (repository.IsLocalDbFileManaged == true)
            {
                items = ModuleExtensions.ExecuteMetaSQL<RepositoryItems>(repository, "STR.SLT010.LD01", new
                {
                    ApplicationID = applicationID,
                    BusinessID = businessID,
                    RepositoryID = repositoryID,
                    DependencyID = sourceDependencyID
                });
            }
            else
            {
                items = await moduleApiClient.GetRepositoryItems(applicationID, repositoryID, sourceDependencyID, businessID);
            }

            if (items != null && items.Count > 0)
            {
                for (var i = 0; i < items.Count; i++)
                {
                    var item = items[i];


                    bool isDataUpsert;
                    if (repository.IsLocalDbFileManaged == true)
                    {
                        isDataUpsert = ModuleExtensions.ExecuteMetaSQL(ReturnType.NonQuery, repository, "STR.SLT010.UD01", new
                        {
                            ApplicationID = applicationID,
                            item.BusinessID,
                            RepositoryID = repositoryID,
                            item.ItemID,
                            SourceDependencyID = item.DependencyID,
                            TargetDependencyID = targetDependencyID
                        }) > 0;
                    }
                    else
                    {
                        item.ApplicationID = applicationID;
                        isDataUpsert = await moduleApiClient.UpdateDependencyID(item, targetDependencyID);
                    }

                    if (isDataUpsert == false)
                    {
                        jsonContentResult.Result = false;
                        jsonContentResult.Message = "UpdateDependencyID 데이터 거래 오류";
                        logger.Warning("[{LogCategory}] 데이터 거래 오류 " + JsonConvert.SerializeObject(item), "StorageController/UpdateDependencyID");
                        return Content(JsonConvert.SerializeObject(jsonContentResult), "application/json");
                    }
                }
            }
            else
            {
                jsonContentResult.Message = $"DependencyID: '{sourceDependencyID}' 파일 요청 정보 확인 필요";
                _ = Content(JsonConvert.SerializeObject(jsonContentResult), "application/json");
            }

            jsonContentResult.Result = true;
            ActionResult result = Content(JsonConvert.SerializeObject(jsonContentResult), "application/json");

            return result;
        }

        private async Task<ActionResult> UpdateFileName(JsonContentResult jsonContentResult)
        {
            _ = BadRequest();
            var applicationID = Request.Query["ApplicationID"].ToString();
            var repositoryID = Request.Query["RepositoryID"].ToString();
            var itemID = Request.Query["ItemID"].ToString();
            var changeFileName = Request.Query["FileName"].ToString();
            var businessID = string.IsNullOrWhiteSpace(Request.Query["BusinessID"]) ? "0" : Request.Query["BusinessID"].ToString();

            if (string.IsNullOrWhiteSpace(repositoryID) || string.IsNullOrWhiteSpace(itemID) || string.IsNullOrWhiteSpace(changeFileName))
            {
                jsonContentResult.Message = $"UpdateFileName 요청 정보가 유효하지 않습니다, repositoryID: {repositoryID}, itemID: {itemID}, fileName: {changeFileName}";
                return BadRequest(jsonContentResult.Message);
            }

            if (StoragePathGuard.IsSafeFileName(changeFileName) == false)
            {
                jsonContentResult.Message = "UpdateFileName 변경할 파일명 확인 필요";
                return BadRequest(jsonContentResult.Message);
            }

            var repository = moduleApiClient.GetRepository(applicationID, repositoryID);
            if (repository == null)
            {
                jsonContentResult.Message = "UpdateFileName RepositoryID 요청 정보 확인 필요";
                return BadRequest(jsonContentResult.Message);
            }

            if (HasDisallowedExtension(repository.UploadExtensions, changeFileName) == true)
            {
                jsonContentResult.Message = "UpdateFileName 변경할 수 없는 파일 확장자입니다";
                return BadRequest(jsonContentResult.Message);
            }

            RepositoryItems? item = null;
            if (repository.IsLocalDbFileManaged == true)
            {
                var items = ModuleExtensions.ExecuteMetaSQL<RepositoryItems>(repository, "STR.SLT010.GD01", new
                {
                    ApplicationID = applicationID,
                    BusinessID = businessID,
                    RepositoryID = repositoryID,
                    ItemID = itemID
                });

                if (items != null && items.Count > 0)
                {
                    item = items[0];
                }
            }
            else
            {
                item = await moduleApiClient.GetRepositoryItem(applicationID, repositoryID, itemID, businessID);
            }

            ActionResult result;
            if (item != null)
            {
                if (item.FileName.Trim() == changeFileName.Trim())
                {
                    jsonContentResult.Message = "동일한 파일명으로 변경 불가";
                    return BadRequest(jsonContentResult.Message);
                }

                var repositoryManager = new RepositoryManager();
                repositoryManager.PersistenceDirectoryPath = repositoryManager.GetRepositoryItemPath(repository, item);
                var relativeDirectoryPath = repositoryManager.GetRelativePath(repository, item);
                var relativeDirectoryUrlPath = string.IsNullOrWhiteSpace(relativeDirectoryPath) ? "" : relativeDirectoryPath;
                relativeDirectoryUrlPath = relativeDirectoryUrlPath.Length <= 1 ? "" : relativeDirectoryUrlPath.SubstringSafe(relativeDirectoryUrlPath.Length - 1) == "/" ? relativeDirectoryUrlPath : relativeDirectoryUrlPath + "/";
                var storageProvider = storageProviderFactory.Create(repository, item);
                if (storageProvider == null)
                {
                    var errorText = $"ApplicationID: {repository.ApplicationID}, RepositoryID: {repository.RepositoryID}, StorageType: {repository.StorageType} 확인 필요";
                    logger.Warning("[{LogCategory}] " + errorText, "StorageController/UpdateFileName");
                    result = BadRequest(errorText);
                    return result;
                }

                var sourceFileName = repository.IsFileNameEncrypt ? item.ItemID : item.FileName;
                var sourceBlobID = relativeDirectoryUrlPath + sourceFileName;

                var isExistFile = await storageProvider.FileExistsAsync(sourceBlobID);
                if (isExistFile == true)
                {
                    var newBlobID = relativeDirectoryUrlPath + changeFileName;
                    await storageProvider.MoveAsync(sourceBlobID, newBlobID, item.MimeType);
                }
                else
                {
                    jsonContentResult.Message = $"파일 없음, 파일 요청 정보 확인 필요. repositoryID: {repositoryID}, itemID: {itemID}, fileName: {changeFileName}";
                    return BadRequest(jsonContentResult.Message);
                }

                var backupItemID = item.ItemID;
                item.ApplicationID = applicationID;
                item.ItemID = changeFileName;
                item.PhysicalPath = item.PhysicalPath.Replace(item.FileName, changeFileName);
                item.RelativePath = item.RelativePath.Replace(item.FileName, changeFileName);
                item.AbsolutePath = item.AbsolutePath.Replace(item.FileName, changeFileName);
                item.FileName = changeFileName;


                bool isDataUpsert;
                if (repository.IsLocalDbFileManaged == true)
                {
                    isDataUpsert = ModuleExtensions.ExecuteMetaSQL(ReturnType.NonQuery, repository, "STR.SLT010.UD02", new
                    {
                        ApplicationID = applicationID,
                        item.BusinessID,
                        RepositoryID = repositoryID,
                        item.ItemID,
                        item.FileName,
                    }) > 0;
                }
                else
                {
                    isDataUpsert = await moduleApiClient.UpdateFileName(item, backupItemID);
                }

                if (isDataUpsert == false)
                {
                    jsonContentResult.Result = false;
                    jsonContentResult.Message = "UpdateFileName 데이터 거래 오류";
                    return Content(JsonConvert.SerializeObject(jsonContentResult), "application/json");
                }
            }
            else
            {
                jsonContentResult.Message = $"데이터 없음, 파일 요청 정보 확인 필요. repositoryID: {repositoryID}, itemID: {itemID}, fileName: {changeFileName}";
                return BadRequest(jsonContentResult.Message);
            }

            jsonContentResult.Result = true;
            result = Content(JsonConvert.SerializeObject(jsonContentResult), "application/json");
            return result;
        }

        private async Task<ActionResult> GetItem(JsonContentResult jsonContentResult)
        {
            _ = BadRequest();
            var applicationID = Request.Query["ApplicationID"].ToString();
            var repositoryID = Request.Query["RepositoryID"].ToString();
            var itemID = Request.Query["ItemID"].ToString();
            var businessID = string.IsNullOrWhiteSpace(Request.Query["BusinessID"]) ? "0" : Request.Query["BusinessID"].ToString();

            if (string.IsNullOrWhiteSpace(applicationID) || string.IsNullOrWhiteSpace(repositoryID) || string.IsNullOrWhiteSpace(itemID))
            {
                jsonContentResult.Message = $"GetItem 요청 정보가 유효하지 않습니다, repositoryID: {repositoryID}, dependencyID: {itemID}";
                return Content(JsonConvert.SerializeObject(jsonContentResult), "application/json");
            }

            var repository = moduleApiClient.GetRepository(applicationID, repositoryID);
            if (repository == null)
            {
                jsonContentResult.Message = $"RepositoryID: '{repositoryID}' 파일 요청 정보 확인 필요";
                return Content(JsonConvert.SerializeObject(jsonContentResult), "application/json");
            }

            RepositoryItems? item = null;
            if (repository.IsLocalDbFileManaged == true)
            {
                var items = ModuleExtensions.ExecuteMetaSQL<RepositoryItems>(repository, "STR.SLT010.GD01", new
                {
                    ApplicationID = applicationID,
                    BusinessID = businessID,
                    RepositoryID = repositoryID,
                    ItemID = itemID
                });

                if (items != null && items.Count > 0)
                {
                    item = items[0];
                }
            }
            else
            {
                item = await moduleApiClient.GetRepositoryItem(applicationID, repositoryID, itemID, businessID);
            }

            ActionResult result;
            if (item != null)
            {
                var entity = new
                {
                    item.ItemID,
                    item.RepositoryID,
                    item.DependencyID,
                    item.FileName,
                    item.SortingNo,
                    item.AbsolutePath,
                    item.RelativePath,
                    item.Extension,
                    item.Size,
                    item.MimeType,
                    item.CustomPath1,
                    item.CustomPath2,
                    item.CustomPath3,
                    item.PolicyPath,
                    item.MD5
                };

                jsonContentResult.Result = true;
                result = Content(JsonConvert.SerializeObject(entity), "application/json");
            }
            else
            {
                jsonContentResult.Message = $"ItemID: '{itemID}' 파일 요청 정보 확인 필요";
                return Content(JsonConvert.SerializeObject(jsonContentResult), "application/json");
            }

            return result;
        }

        private async Task<ActionResult> GetItems(JsonContentResult jsonContentResult)
        {
            _ = BadRequest();
            var applicationID = Request.Query["ApplicationID"].ToString();
            var repositoryID = Request.Query["RepositoryID"].ToString();
            var dependencyID = Request.Query["DependencyID"].ToString();
            var businessID = string.IsNullOrWhiteSpace(Request.Query["BusinessID"]) ? "0" : Request.Query["BusinessID"].ToString();

            if (string.IsNullOrWhiteSpace(repositoryID) || string.IsNullOrWhiteSpace(dependencyID))
            {
                jsonContentResult.Message = $"GetItems 요청 정보가 유효하지 않습니다, repositoryID: {repositoryID}, dependencyID: {dependencyID}";
                return Content(JsonConvert.SerializeObject(jsonContentResult), "application/json");
            }

            var repository = moduleApiClient.GetRepository(applicationID, repositoryID);
            if (repository == null)
            {
                jsonContentResult.Message = $"RepositoryID: '{repositoryID}' 파일 요청 정보 확인 필요";
                return Content(JsonConvert.SerializeObject(jsonContentResult), "application/json");
            }

            List<RepositoryItems>? items;
            if (repository.IsLocalDbFileManaged == true)
            {
                items = ModuleExtensions.ExecuteMetaSQL<RepositoryItems>(repository, "STR.SLT010.LD01", new
                {
                    ApplicationID = applicationID,
                    BusinessID = businessID,
                    RepositoryID = repositoryID,
                    DependencyID = dependencyID
                });
            }
            else
            {
                items = await moduleApiClient.GetRepositoryItems(applicationID, repositoryID, dependencyID, businessID);
            }

            var entitys = new List<dynamic>();
            if (items != null)
            {
                foreach (var item in items)
                {
                    entitys.Add(new
                    {
                        item.ItemID,
                        item.RepositoryID,
                        item.DependencyID,
                        item.FileName,
                        item.SortingNo,
                        item.AbsolutePath,
                        item.RelativePath,
                        item.Extension,
                        item.Size,
                        item.MimeType,
                        item.CustomPath1,
                        item.CustomPath2,
                        item.CustomPath3,
                        item.PolicyPath,
                        item.MD5
                    });
                }
            }
            else
            {
                jsonContentResult.Message = $"DependencyID: '{dependencyID}' 파일 요청 정보 확인 필요";
                return Content(JsonConvert.SerializeObject(jsonContentResult), "application/json");
            }

            jsonContentResult.Result = true;
            ActionResult result = Content(JsonConvert.SerializeObject(entitys), "application/json");

            return result;
        }

        [HttpGet("[action]")]
        public ContentResult GetRepository(string applicationID, string repositoryID)
        {
            var result = "{}";

            if (!string.IsNullOrWhiteSpace(repositoryID))
            {
                var repository = moduleApiClient.GetRepository(applicationID, repositoryID);

                if (repository != null)
                {
                    var entity = new
                    {
                        repository.RepositoryID,
                        repository.RepositoryName,
                        repository.StorageType,
                        repository.IsMultiUpload,
                        repository.IsAutoPath,
                        repository.PolicyPathID,
                        UploadType = repository.UploadTypeID,
                        repository.UploadExtensions,
                        repository.UploadCount,
                        repository.UploadSizeLimit
                    };
                    result = JsonConvert.SerializeObject(entity);
                }
            }

            return Content(result, "application/json");
        }

        [HttpPost("[action]")]
        public async Task<ActionResult> UploadFile([FromForm] IFormFile? file)
        {
            var result = new FileUploadResult
            {
                Result = false
            };
            var applicationID = Request.Query["ApplicationID"].ToString();
            var repositoryID = Request.Query["RepositoryID"].ToString();
            var dependencyID = Request.Query["DependencyID"].ToString();
            var businessID = string.IsNullOrWhiteSpace(Request.Query["BusinessID"]) ? "0" : Request.Query["BusinessID"].ToString();

            if (string.IsNullOrWhiteSpace(repositoryID) || string.IsNullOrWhiteSpace(dependencyID))
            {
                result.Message = "UploadFile RepositoryID 또는 DependencyID 필수 요청 정보 필요";
                return Content(JsonConvert.SerializeObject(result), "application/json");
            }

            var repository = moduleApiClient.GetRepository(applicationID, repositoryID);
            if (repository == null)
            {
                result.Message = "UploadFile RepositoryID 요청 정보 확인 필요";
                return Content(JsonConvert.SerializeObject(result), "application/json");
            }

            var sortingNo = string.IsNullOrWhiteSpace(Request.Query["SortingNo"]) ? 1 : Request.Query["SortingNo"].ToString().GetInt();
            var saveFileName = string.IsNullOrWhiteSpace(Request.Query["FileName"]) ? "" : Request.Query["FileName"].ToString();
            var comment = string.IsNullOrWhiteSpace(Request.Query["Comment"]) ? "" : Request.Query["Comment"].ToString();
            var customPath1 = string.IsNullOrWhiteSpace(Request.Query["CustomPath1"]) ? "" : Request.Query["CustomPath1"].ToString();
            var customPath2 = string.IsNullOrWhiteSpace(Request.Query["CustomPath2"]) ? "" : Request.Query["CustomPath2"].ToString();
            var customPath3 = string.IsNullOrWhiteSpace(Request.Query["CustomPath3"]) ? "" : Request.Query["CustomPath3"].ToString();
            var userID = string.IsNullOrWhiteSpace(Request.Query["UserID"]) ? "" : Request.Query["UserID"].ToString();

            if (IsSafeRelativePath(customPath1) == false || IsSafeRelativePath(customPath2) == false || IsSafeRelativePath(customPath3) == false)
            {
                result.Message = "UploadFile CustomPath 요청 정보 확인 필요";
                return Content(JsonConvert.SerializeObject(result), "application/json");
            }

            var clientFileName = Request.HasFormContentType == true ? file?.FileName : WebUtility.UrlDecode(Request.Headers["X-File-Name"].ToString());
            if (HasUnsafeFileName(saveFileName, clientFileName) == true)
            {
                logger.Warning("[{LogCategory}] 허용되지 않는 업로드 파일명, RepositoryID: {RepositoryID}, FileName: {FileName}, ClientFileName: {ClientFileName}", "StorageController/UploadFile", repositoryID, saveFileName, clientFileName);
                result.Message = "UploadFile 파일명 확인 필요";
                return Content(JsonConvert.SerializeObject(result), "application/json");
            }

            if (HasDisallowedExtension(repository.UploadExtensions, saveFileName, clientFileName) == true)
            {
                result.Message = "UploadFile 업로드할 수 없는 파일 확장자입니다";
                return Content(JsonConvert.SerializeObject(result), "application/json");
            }

            var policyTime = DateTime.Now;
            RepositoryItems? repositoryItem = null;
            if (Request.HasFormContentType == true)
            {
                if (file == null)
                {
                    result.Message = "업로드 파일 정보 없음";
                    return Content(JsonConvert.SerializeObject(result), "application/json");
                }
                else
                {
                    var streamToUpload = new MemoryStream();
                    try
                    {
                        if (repository.UploadSizeLimit < file.Length)
                        {
                            result.Message = repository.UploadSizeLimit.ToByteSize() + " 이상 업로드 할 수 없습니다";
                            return Content(JsonConvert.SerializeObject(result), "application/json");
                        }

                        var repositoryManager = new RepositoryManager();
                        repositoryManager.PersistenceDirectoryPath = repositoryManager.GetPhysicalPath(repository, customPath1, customPath2, customPath3, policyTime);
                        var relativeDirectoryPath = repositoryManager.GetRelativePath(repository, customPath1, customPath2, customPath3, policyTime);
                        var relativeDirectoryUrlPath = string.IsNullOrWhiteSpace(relativeDirectoryPath) ? "" : relativeDirectoryPath;
                        relativeDirectoryUrlPath = relativeDirectoryUrlPath.Length <= 1 ? "" : relativeDirectoryUrlPath.SubstringSafe(relativeDirectoryUrlPath.Length - 1) == "/" ? relativeDirectoryUrlPath : relativeDirectoryUrlPath + "/";

                        var storageProvider = storageProviderFactory.Create(repository, customPath1, customPath2, customPath3, policyTime);
                        if (storageProvider == null)
                        {
                            var errorText = $"ApplicationID: {repository.ApplicationID}, RepositoryID: {repository.RepositoryID}, StorageType: {repository.StorageType} 확인 필요";
                            logger.Warning("[{LogCategory}] " + errorText, "StorageController/UploadFile");
                            result.Message = errorText;
                            return Content(JsonConvert.SerializeObject(result), "application/json");
                        }

                        if (repository.IsMultiUpload == true)
                        {
                            List<RepositoryItems>? items;
                            if (repository.IsFileUploadDownloadOnly == true)
                            {
                                result.RemainingCount = repository.UploadCount;
                            }
                            else
                            {
                                if (repository.IsLocalDbFileManaged == true)
                                {
                                    items = ModuleExtensions.ExecuteMetaSQL<RepositoryItems>(repository, "STR.SLT010.LD01", new
                                    {
                                        ApplicationID = applicationID,
                                        BusinessID = businessID,
                                        RepositoryID = repositoryID,
                                        DependencyID = dependencyID
                                    });
                                }
                                else
                                {
                                    items = await moduleApiClient.GetRepositoryItems(applicationID, repositoryID, dependencyID, businessID);
                                }

                                if (items != null && items.Count > 0)
                                {
                                    if (items.Count >= repository.UploadCount)
                                    {
                                        result.Message = $"{repository.UploadCount} 건 이상 파일 업로드 할 수 없습니다";
                                        return Content(JsonConvert.SerializeObject(result), "application/json");
                                    }
                                }

                                result.RemainingCount = repository.UploadCount - (items == null ? 1 : items.Count + 1);
                            }
                        }
                        else
                        {
                            List<RepositoryItems>? items;
                            if (repository.IsFileUploadDownloadOnly == true)
                            {
                                result.RemainingCount = repository.UploadCount;
                            }
                            else
                            {
                                if (repository.IsLocalDbFileManaged == true)
                                {
                                    items = ModuleExtensions.ExecuteMetaSQL<RepositoryItems>(repository, "STR.SLT010.LD01", new
                                    {
                                        ApplicationID = applicationID,
                                        BusinessID = businessID,
                                        RepositoryID = repositoryID,
                                        DependencyID = dependencyID
                                    });
                                }
                                else
                                {
                                    items = await moduleApiClient.GetRepositoryItems(applicationID, repositoryID, dependencyID, businessID);
                                }

                                if (items != null && items.Count > 0)
                                {
                                    foreach (var item in items)
                                    {
                                        string deleteFileName;
                                        if (repository.IsFileNameEncrypt == true)
                                        {
                                            deleteFileName = item.ItemID;
                                        }
                                        else
                                        {
                                            deleteFileName = item.FileName;
                                        }

                                        await (storageProviderFactory.Create(repository, item) ?? storageProvider).DeleteAsync(deleteFileName);

                                        if (repository.IsLocalDbFileManaged == true)
                                        {
                                            ModuleExtensions.ExecuteMetaSQL(ReturnType.NonQuery, repository, "STR.SLT010.DD01", new
                                            {
                                                ApplicationID = applicationID,
                                                item.BusinessID,
                                                RepositoryID = repositoryID,
                                                item.ItemID
                                            });
                                        }
                                        else
                                        {
                                            await moduleApiClient.DeleteRepositoryItem(applicationID, repositoryID, item.ItemID, item.BusinessID);
                                        }
                                    }
                                }
                            }
                        }

                        var absolutePath = "";
                        var relativePath = "";
                        var policyPath = repositoryManager.GetPolicyPath(repository, policyTime);
                        var fileName = string.IsNullOrWhiteSpace(saveFileName) ? file.FileName : saveFileName;
                        var extension = Path.GetExtension(fileName);
                        if (string.IsNullOrWhiteSpace(extension))
                        {
                            extension = Path.GetExtension(file.FileName);
                        }

                        repositoryItem = new RepositoryItems
                        {
                            ItemID = repository.IsFileNameEncrypt == true ? sequentialIdGenerator.NewId().ToString("N") : fileName,
                            ApplicationID = applicationID,
                            BusinessID = businessID,
                            SortingNo = sortingNo,
                            Comment = comment,
                            FileName = fileName,
                            Extension = extension,
                            MimeType = GetMimeType(file.FileName),
                            Size = file.Length,
                            RepositoryID = repositoryID,
                            DependencyID = dependencyID,
                            CustomPath1 = customPath1,
                            CustomPath2 = customPath2,
                            CustomPath3 = customPath3,
                            PolicyPath = policyPath,
                            CreatedMemberNo = userID,
                            CreatedAt = DateTime.Now
                        };

                        await using (var fileStream = file.OpenReadStream())
                        {
                            await fileStream.CopyToAsync(streamToUpload);
                        }

                        if (repository.UploadTypeID == "Profile" && !string.IsNullOrWhiteSpace(repository.UploadOptions))
                        {
                            var uploadOptions = ParseUploadOptions(repository.UploadOptions);
                            if (IsImagePixelLimitExceeded(streamToUpload) == true)
                            {
                                result.Message = string.Format("이미지 해상도가 허용 범위({0:N0} 픽셀)를 초과했습니다", ModuleConfiguration.MaxImagePixels);
                                return Content(JsonConvert.SerializeObject(result), "application/json");
                            }

                            bool hasThumbnailX = uploadOptions.TryGetValue("ThumbnailX", out int thumbnailX);
                            bool hasThumbnailY = uploadOptions.TryGetValue("ThumbnailY", out int thumbnailY);
                            if (hasThumbnailX == true || hasThumbnailY == true)
                            {
                                thumbnailX = thumbnailX > 0 ? thumbnailX : int.MaxValue;
                                thumbnailY = thumbnailY > 0 ? thumbnailY : int.MaxValue;

                                streamToUpload.Position = 0;
                                using var thumbnailStream = ResizeImage(streamToUpload, thumbnailX, thumbnailY);

                                if (thumbnailStream != null)
                                {
                                    var thumbnailFileName = $"{repositoryItem.ItemID}_thumbnail";
                                    thumbnailStream.Position = 0;
                                    await storageProvider.UploadAsync(thumbnailFileName, thumbnailStream, repositoryItem.MimeType);
                                }
                            }

                            bool hasResizeX = uploadOptions.TryGetValue("ResizeX", out int resizeX);
                            bool hasResizeY = uploadOptions.TryGetValue("ResizeY", out int resizeY);
                            if (hasResizeX == true || hasResizeY == true)
                            {
                                resizeX = resizeX > 0 ? resizeX : int.MaxValue;
                                resizeY = resizeY > 0 ? resizeY : int.MaxValue;

                                streamToUpload.Position = 0;
                                var resizedStream = ResizeImage(streamToUpload, resizeX, resizeY);
                                if (resizedStream != null)
                                {
                                    streamToUpload = resizedStream;
                                    repositoryItem.Size = streamToUpload.Length;
                                }
                            }
                            streamToUpload.Position = 0;
                        }

                        switch (StorageTypes.Normalize(repository.StorageType))
                        {
                            case "AzureBlob":
                            case "AwsS3":
                            case "GoogleCloudStorage":
                                var blobID = relativeDirectoryUrlPath + repositoryItem.ItemID;

                                if (repository.IsFileNameEncrypt == false && repository.IsFileOverWrite == false)
                                {
                                    blobID = await storageProvider.GetDuplicateCheckUniqueFileName(blobID);
                                    repositoryItem.ItemID = blobID;
                                    repositoryItem.FileName = blobID;
                                }

                                var (creationTime, lastWriteTime) = await storageProvider.UploadAsync(repositoryItem.ItemID, streamToUpload, repositoryItem.MimeType);

                                repositoryItem.PhysicalPath = "";
                                repositoryItem.MD5 = GetStreamMD5Hash(streamToUpload);
                                repositoryItem.CreationTime = creationTime;
                                repositoryItem.LastWriteTime = lastWriteTime;

                                if (repository.IsVirtualPath == true)
                                {
                                    relativePath = relativeDirectoryUrlPath + repositoryItem.ItemID;
                                    if (string.IsNullOrWhiteSpace(repository.BlobItemUrl))
                                    {
                                        absolutePath = $"//{repository.RepositoryID}.blob.core.windows.net/{repository.BlobContainerID.ToLower()}/";
                                        absolutePath += relativePath;
                                    }
                                    else
                                    {
                                        absolutePath = repository.BlobItemUrl
                                            .Replace("[CONTAINERID]", repository.BlobContainerID.ToLower())
                                            .Replace("[BLOBID]", relativePath);
                                    }
                                }
                                else
                                {
                                    relativePath = $"/http-download-file?repositoryID={repositoryItem.RepositoryID}&itemID={repositoryItem.ItemID}&applicationID={repositoryItem.ApplicationID}";
                                    relativePath = $"{Request.Path.Value?.Replace("/upload-file", "")}{relativePath}";
                                    absolutePath = ModuleConfiguration.FileServerUrl + relativePath;
                                }

                                repositoryItem.RelativePath = relativePath;
                                repositoryItem.AbsolutePath = absolutePath;
                                break;
                            case "FileSystem":
                                var itemPhysicalPath = repositoryManager.GetSavePath(repositoryItem.ItemID);

                                if (repository.IsFileNameEncrypt == false && repository.IsFileOverWrite == false)
                                {
                                    itemPhysicalPath = repositoryManager.GetDuplicateCheckUniqueFileName(itemPhysicalPath);
                                    var renewFileInfo = new FileInfo(itemPhysicalPath);
                                    var renewFileName = renewFileInfo.Name;
                                    repositoryItem.ItemID = renewFileName;
                                    repositoryItem.FileName = renewFileName;
                                }

                                using (var saveFileStream = new FileStream(itemPhysicalPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                                {
                                    streamToUpload.Position = 0;
                                    await streamToUpload.CopyToAsync(saveFileStream);
                                }

                                if (repository.IsKeepFileExtension == true)
                                {
                                    itemPhysicalPath += extension;
                                    using var keepFileStream = new FileStream(itemPhysicalPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
                                    streamToUpload.Position = 0;
                                    await streamToUpload.CopyToAsync(keepFileStream);
                                }

                                var fileInfo = new FileInfo(itemPhysicalPath);
                                repositoryItem.PhysicalPath = itemPhysicalPath;
                                repositoryItem.MD5 = GetFileMD5Hash(itemPhysicalPath);
                                repositoryItem.CreationTime = fileInfo.CreationTime;
                                repositoryItem.LastWriteTime = fileInfo.LastWriteTime;

                                if (repository.IsVirtualPath == true)
                                {
                                    relativePath = $"/{ModuleConfiguration.ModuleID}/{repository.ApplicationID}/{repository.RepositoryID}/";
                                    relativePath = relativePath + relativeDirectoryUrlPath + repositoryItem.ItemID;

                                    absolutePath = ModuleConfiguration.FileServerUrl + relativePath;
                                }
                                else
                                {
                                    relativePath = $"/http-download-file?repositoryID={repositoryItem.RepositoryID}&itemID={repositoryItem.ItemID}&applicationID={repositoryItem.ApplicationID}";
                                    relativePath = $"{Request.Path.Value?.Replace("/upload-file", "")}{relativePath}";
                                    absolutePath = ModuleConfiguration.FileServerUrl + relativePath;
                                }

                                repositoryItem.RelativePath = relativePath;
                                repositoryItem.AbsolutePath = absolutePath;
                                break;
                            default:
                                var errorText = $"ApplicationID: {repository.ApplicationID}, RepositoryID: {repository.RepositoryID}, StorageType: {repository.StorageType} 확인 필요";
                                logger.Warning("[{LogCategory}] " + errorText, "StorageController/UploadFile");
                                return BadRequest(errorText);
                        }

                        var isDataUpsert = false;
                        if (repository.IsFileUploadDownloadOnly == true)
                        {
                            isDataUpsert = true;
                        }
                        else
                        {
                            if (repository.IsLocalDbFileManaged == true)
                            {
                                isDataUpsert = ModuleExtensions.ExecuteMetaSQL(ReturnType.NonQuery, repository, "STR.SLT010.MD01", repositoryItem) > 0;
                            }
                            else
                            {
                                isDataUpsert = await moduleApiClient.UpsertRepositoryItem(repositoryItem);
                            }
                        }

                        if (isDataUpsert == true)
                        {
                            result.ItemID = repositoryItem.ItemID;
                            result.Result = true;
                        }
                        else
                        {
                            result.Message = "UpsertRepositoryItem 데이터 거래 오류";
                            logger.Error("[{LogCategory}] " + $"{result.Message} - {JsonConvert.SerializeObject(repositoryItem)}", "StorageController/UploadFile");
                            return Content(JsonConvert.SerializeObject(result), "application/json");
                        }
                    }
                    catch (Exception exception)
                    {
                        result.Message = exception.Message;
                        logger.Error("[{LogCategory}] " + $"{result.Message} - {JsonConvert.SerializeObject(repositoryItem)}", "StorageController/UploadFile");
                        return Content(JsonConvert.SerializeObject(result), "application/json");
                    }
                    finally
                    {
                        streamToUpload.Close();
                        streamToUpload.Dispose();
                    }
                }
            }
            else
            {
                string? xFileName = Request.Headers["X-File-Name"];
                string? xFileSize = Request.Headers["X-File-Size"];

                if (string.IsNullOrWhiteSpace(xFileName) || string.IsNullOrWhiteSpace(xFileSize))
                {
                    result.Message = "업로드 파일 정보 없음";
                    return Content(JsonConvert.SerializeObject(result), "application/json");
                }
                else
                {
                    var streamToUpload = new MemoryStream();
                    try
                    {
                        xFileName = WebUtility.UrlDecode(xFileName);
                        var fileName = string.IsNullOrWhiteSpace(saveFileName) ? xFileName : saveFileName;
                        var fileLength = xFileSize.GetLong();

                        if (repository.UploadSizeLimit < fileLength)
                        {
                            result.Message = repository.UploadSizeLimit.ToByteSize() + " 이상 업로드 할 수 없습니다";
                            return Content(JsonConvert.SerializeObject(result), "application/json");
                        }

                        var receivedLength = await CopyRequestBodyAsync(streamToUpload, repository.UploadSizeLimit);
                        if (receivedLength < 0)
                        {
                            result.Message = repository.UploadSizeLimit.ToByteSize() + " 이상 업로드 할 수 없습니다";
                            return Content(JsonConvert.SerializeObject(result), "application/json");
                        }

                        if (receivedLength == 0 && fileLength > 0)
                        {
                            result.Message = "업로드 본문이 비어 있습니다";
                            return Content(JsonConvert.SerializeObject(result), "application/json");
                        }

                        var repositoryManager = new RepositoryManager();
                        repositoryManager.PersistenceDirectoryPath = repositoryManager.GetPhysicalPath(repository, customPath1, customPath2, customPath3, policyTime);
                        var relativeDirectoryPath = repositoryManager.GetRelativePath(repository, customPath1, customPath2, customPath3, policyTime);
                        var relativeDirectoryUrlPath = string.IsNullOrWhiteSpace(relativeDirectoryPath) ? "" : relativeDirectoryPath;
                        relativeDirectoryUrlPath = relativeDirectoryUrlPath.Length <= 1 ? "" : relativeDirectoryUrlPath.SubstringSafe(relativeDirectoryUrlPath.Length - 1) == "/" ? relativeDirectoryUrlPath : relativeDirectoryUrlPath + "/";

                        var storageProvider = storageProviderFactory.Create(repository, customPath1, customPath2, customPath3, policyTime);
                        if (storageProvider == null)
                        {
                            var errorText = $"ApplicationID: {repository.ApplicationID}, RepositoryID: {repository.RepositoryID}, StorageType: {repository.StorageType} 확인 필요";
                            logger.Warning("[{LogCategory}] " + errorText, "StorageController/UploadFile");
                            result.Message = errorText;
                            return Content(JsonConvert.SerializeObject(result), "application/json");
                        }

                        if (repository.IsMultiUpload == true)
                        {
                            List<RepositoryItems>? items = null;
                            if (repository.IsLocalDbFileManaged == true)
                            {
                                items = ModuleExtensions.ExecuteMetaSQL<RepositoryItems>(repository, "STR.SLT010.LD01", new
                                {
                                    ApplicationID = applicationID,
                                    BusinessID = businessID,
                                    RepositoryID = repositoryID,
                                    DependencyID = dependencyID
                                });
                            }
                            else
                            {
                                items = await moduleApiClient.GetRepositoryItems(applicationID, repositoryID, dependencyID, businessID);
                            }

                            if (items != null && items.Count > 0)
                            {
                                if (items.Count >= repository.UploadCount)
                                {
                                    result.Message = $"{repository.UploadCount} 건 이상 파일 업로드 할 수 없습니다";
                                    return Content(JsonConvert.SerializeObject(result), "application/json");
                                }
                            }

                            result.RemainingCount = repository.UploadCount - (items == null ? 1 : items.Count + 1);
                        }
                        else
                        {
                            List<RepositoryItems>? items = null;
                            if (repository.IsLocalDbFileManaged == true)
                            {
                                items = ModuleExtensions.ExecuteMetaSQL<RepositoryItems>(repository, "STR.SLT010.LD01", new
                                {
                                    ApplicationID = applicationID,
                                    BusinessID = businessID,
                                    RepositoryID = repositoryID,
                                    DependencyID = dependencyID
                                });
                            }
                            else
                            {
                                items = await moduleApiClient.GetRepositoryItems(applicationID, repositoryID, dependencyID, businessID);
                            }

                            if (items != null && items.Count > 0)
                            {
                                foreach (var item in items)
                                {
                                    string deleteFileName;
                                    if (repository.IsFileNameEncrypt == true)
                                    {
                                        deleteFileName = item.ItemID;
                                    }
                                    else
                                    {
                                        deleteFileName = item.FileName;
                                    }


                                    await (storageProviderFactory.Create(repository, item) ?? storageProvider).DeleteAsync(deleteFileName);

                                    if (repository.IsLocalDbFileManaged == true)
                                    {
                                        ModuleExtensions.ExecuteMetaSQL(ReturnType.NonQuery, repository, "STR.SLT010.DD01", new
                                        {
                                            ApplicationID = applicationID,
                                            item.BusinessID,
                                            RepositoryID = repositoryID,
                                            item.ItemID
                                        });
                                    }
                                    else
                                    {
                                        await moduleApiClient.DeleteRepositoryItem(applicationID, repositoryID, item.ItemID, item.BusinessID);
                                    }
                                }
                            }
                        }

                        var absolutePath = "";
                        var relativePath = "";
                        var policyPath = repositoryManager.GetPolicyPath(repository, policyTime);
                        var extension = Path.GetExtension(fileName);
                        if (string.IsNullOrWhiteSpace(extension))
                        {
                            extension = Path.GetExtension(xFileName);
                        }

                        repositoryItem = new RepositoryItems
                        {
                            ItemID = repository.IsFileNameEncrypt == true ? sequentialIdGenerator.NewId().ToString("N") : fileName,
                            ApplicationID = applicationID,
                            BusinessID = businessID,
                            SortingNo = sortingNo,
                            Comment = comment,
                            FileName = fileName,
                            Extension = extension,
                            MimeType = GetMimeType(xFileName),
                            Size = streamToUpload.Length,
                            RepositoryID = repositoryID,
                            DependencyID = dependencyID,
                            CustomPath1 = customPath1,
                            CustomPath2 = customPath2,
                            CustomPath3 = customPath3,
                            PolicyPath = policyPath,
                            CreatedMemberNo = userID,
                            CreatedAt = DateTime.Now
                        };

                        if (repository.UploadTypeID == "Profile" && !string.IsNullOrWhiteSpace(repository.UploadOptions))
                        {
                            var uploadOptions = ParseUploadOptions(repository.UploadOptions);
                            if (IsImagePixelLimitExceeded(streamToUpload) == true)
                            {
                                result.Message = string.Format("이미지 해상도가 허용 범위({0:N0} 픽셀)를 초과했습니다", ModuleConfiguration.MaxImagePixels);
                                return Content(JsonConvert.SerializeObject(result), "application/json");
                            }

                            bool hasThumbnailX = uploadOptions.TryGetValue("ThumbnailX", out int thumbnailX);
                            bool hasThumbnailY = uploadOptions.TryGetValue("ThumbnailY", out int thumbnailY);
                            if (hasThumbnailX == true || hasThumbnailY == true)
                            {
                                thumbnailX = thumbnailX > 0 ? thumbnailX : int.MaxValue;
                                thumbnailY = thumbnailY > 0 ? thumbnailY : int.MaxValue;

                                streamToUpload.Position = 0;
                                using var thumbnailStream = ResizeImage(streamToUpload, thumbnailX, thumbnailY);
                                if (thumbnailStream != null)
                                {
                                    var thumbnailFileName = $"{repositoryItem.ItemID}_thumbnail";
                                    thumbnailStream.Position = 0;
                                    await storageProvider.UploadAsync(thumbnailFileName, thumbnailStream, repositoryItem.MimeType);
                                }
                            }

                            bool hasResizeX = uploadOptions.TryGetValue("ResizeX", out int resizeX);
                            bool hasResizeY = uploadOptions.TryGetValue("ResizeY", out int resizeY);
                            if (hasResizeX == true || hasResizeY == true)
                            {
                                resizeX = resizeX > 0 ? resizeX : int.MaxValue;
                                resizeY = resizeY > 0 ? resizeY : int.MaxValue;

                                streamToUpload.Position = 0;
                                var resizedStream = ResizeImage(streamToUpload, resizeX, resizeY);
                                if (resizedStream != null)
                                {
                                    streamToUpload = resizedStream;
                                    repositoryItem.Size = streamToUpload.Length;
                                }
                            }
                            streamToUpload.Position = 0;
                        }

                        switch (StorageTypes.Normalize(repository.StorageType))
                        {
                            case "AzureBlob":
                            case "AwsS3":
                            case "GoogleCloudStorage":
                                var blobID = relativeDirectoryUrlPath + repositoryItem.ItemID;

                                if (repository.IsFileNameEncrypt == false && repository.IsFileOverWrite == false)
                                {
                                    blobID = await storageProvider.GetDuplicateCheckUniqueFileName(blobID);
                                    repositoryItem.ItemID = blobID;
                                    repositoryItem.FileName = blobID;
                                }

                                var (creationTime, lastWriteTime) = await storageProvider.UploadAsync(repositoryItem.ItemID, streamToUpload, repositoryItem.MimeType);

                                repositoryItem.PhysicalPath = "";
                                repositoryItem.MD5 = GetStreamMD5Hash(streamToUpload);
                                repositoryItem.CreationTime = creationTime;
                                repositoryItem.LastWriteTime = lastWriteTime;

                                if (repository.IsVirtualPath == true)
                                {
                                    relativePath = relativeDirectoryUrlPath + repositoryItem.ItemID;
                                    if (string.IsNullOrWhiteSpace(repository.BlobItemUrl))
                                    {
                                        absolutePath = $"//{repository.RepositoryID}.blob.core.windows.net/{repository.BlobContainerID.ToLower()}/";
                                        absolutePath += relativePath;
                                    }
                                    else
                                    {
                                        absolutePath = repository.BlobItemUrl
                                            .Replace("[CONTAINERID]", repository.BlobContainerID.ToLower())
                                            .Replace("[BLOBID]", relativePath);
                                    }
                                }
                                else
                                {
                                    relativePath = $"/http-download-file?repositoryID={repositoryItem.RepositoryID}&itemID={repositoryItem.ItemID}&applicationID={repositoryItem.ApplicationID}";
                                    relativePath = $"{Request.Path.Value?.Replace("/upload-file", "")}{relativePath}";
                                    absolutePath = ModuleConfiguration.FileServerUrl + relativePath;
                                }

                                repositoryItem.RelativePath = relativePath;
                                repositoryItem.AbsolutePath = absolutePath;
                                break;
                            case "FileSystem":
                                var itemPhysicalPath = repositoryManager.GetSavePath(repositoryItem.ItemID);

                                if (repository.IsFileNameEncrypt == false && repository.IsFileOverWrite == false)
                                {
                                    itemPhysicalPath = repositoryManager.GetDuplicateCheckUniqueFileName(itemPhysicalPath);
                                    var renewFileInfo = new FileInfo(itemPhysicalPath);
                                    var renewFileName = renewFileInfo.Name;
                                    repositoryItem.ItemID = renewFileName;
                                    repositoryItem.FileName = renewFileName;
                                }

                                using (var saveFileStream = new FileStream(itemPhysicalPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                                {
                                    streamToUpload.Position = 0;
                                    await streamToUpload.CopyToAsync(saveFileStream);
                                }

                                if (repository.IsKeepFileExtension == true)
                                {
                                    itemPhysicalPath += extension;
                                    using var keepFileStream = new FileStream(itemPhysicalPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
                                    streamToUpload.Position = 0;
                                    await streamToUpload.CopyToAsync(keepFileStream);
                                }

                                var fileInfo = new FileInfo(itemPhysicalPath);
                                repositoryItem.PhysicalPath = itemPhysicalPath;
                                repositoryItem.MD5 = GetFileMD5Hash(itemPhysicalPath);
                                repositoryItem.CreationTime = fileInfo.CreationTime;
                                repositoryItem.LastWriteTime = fileInfo.LastWriteTime;

                                if (repository.IsVirtualPath == true)
                                {
                                    relativePath = $"/{ModuleConfiguration.ModuleID}/{repository.ApplicationID}/{repository.RepositoryID}/";
                                    relativePath = relativePath + relativeDirectoryUrlPath + repositoryItem.ItemID;

                                    absolutePath = ModuleConfiguration.FileServerUrl + relativePath;
                                }
                                else
                                {
                                    relativePath = $"/http-download-file?repositoryID={repositoryItem.RepositoryID}&itemID={repositoryItem.ItemID}&applicationID={repositoryItem.ApplicationID}";
                                    relativePath = $"{Request.Path.Value?.Replace("/upload-file", "")}{relativePath}";
                                    absolutePath = ModuleConfiguration.FileServerUrl + relativePath;
                                }

                                repositoryItem.RelativePath = relativePath;
                                repositoryItem.AbsolutePath = absolutePath;
                                break;
                            default:
                                var errorText = $"ApplicationID: {repository.ApplicationID}, RepositoryID: {repository.RepositoryID}, StorageType: {repository.StorageType} 확인 필요";
                                logger.Warning("[{LogCategory}] " + errorText, "StorageController/UploadFile");
                                return BadRequest(errorText);
                        }

                        var isDataUpsert = false;
                        if (repository.IsFileUploadDownloadOnly == true)
                        {
                            isDataUpsert = true;
                        }
                        else
                        {
                            if (repository.IsLocalDbFileManaged == true)
                            {
                                isDataUpsert = ModuleExtensions.ExecuteMetaSQL(ReturnType.NonQuery, repository, "STR.SLT010.MD01", repositoryItem) > 0;
                            }
                            else
                            {
                                isDataUpsert = await moduleApiClient.UpsertRepositoryItem(repositoryItem);
                            }
                        }

                        if (isDataUpsert == true)
                        {
                            result.ItemID = repositoryItem.ItemID;
                            result.Result = true;
                        }
                        else
                        {
                            result.Message = "UpsertRepositoryItem 데이터 거래 오류";
                            logger.Error("[{LogCategory}] " + $"{result.Message} - {JsonConvert.SerializeObject(repositoryItem)}", "StorageController/UploadFile");
                            return Content(JsonConvert.SerializeObject(result), "application/json");
                        }
                    }
                    catch (Exception exception)
                    {
                        result.Message = exception.Message;
                        logger.Error("[{LogCategory}] " + $"{result.Message} - {JsonConvert.SerializeObject(repositoryItem)}", "StorageController/UploadFile");
                        return Content(JsonConvert.SerializeObject(result), "application/json");
                    }
                    finally
                    {
                        streamToUpload.Close();
                        streamToUpload.Dispose();
                    }
                }
            }

            var entity = new
            {
                repositoryItem.ItemID,
                repositoryItem.RepositoryID,
                repositoryItem.DependencyID,
                repositoryItem.FileName,
                repositoryItem.SortingNo,
                repositoryItem.AbsolutePath,
                repositoryItem.RelativePath,
                repositoryItem.Extension,
                repositoryItem.Size,
                repositoryItem.MimeType,
                repositoryItem.CustomPath1,
                repositoryItem.CustomPath2,
                repositoryItem.CustomPath3,
                repositoryItem.PolicyPath,
                repositoryItem.MD5
            };

            Response.Headers.Append("Access-Control-Expose-Headers", "FileModelType, FileResult");
            Response.Headers.Append("FileModelType", "FileItemResult");
            Response.Headers.Append("FileResult", Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(entity))));
            Response.Headers.Append("X-Frame-Options", ModuleConfiguration.XFrameOptions);
            Response.Headers.Append("Content-Security-Policy", ModuleConfiguration.ContentSecurityPolicy);
            return Content(JsonConvert.SerializeObject(result), "application/json");
        }

        [HttpPost("[action]")]
        public async Task<ActionResult> UploadFiles([FromForm] List<IFormFile> files)
        {
            var result = new MultiFileUploadResult
            {
                Result = false
            };
            var elementID = Request.Query["ElementID"].ToString();
            var applicationID = Request.Query["ApplicationID"].ToString();
            var repositoryID = Request.Query["RepositoryID"].ToString();
            var dependencyID = Request.Query["DependencyID"].ToString();
            var businessID = string.IsNullOrWhiteSpace(Request.Query["BusinessID"]) ? "0" : Request.Query["BusinessID"].ToString();

            if (string.IsNullOrWhiteSpace(repositoryID) || string.IsNullOrWhiteSpace(dependencyID))
            {
                result.Message = "UploadFiles RepositoryID 또는 DependencyID 필수 요청 정보 필요";
                return Content(JsonConvert.SerializeObject(result), "application/json");
            }

            var repository = moduleApiClient.GetRepository(applicationID, repositoryID);
            if (repository == null)
            {
                result.Message = "UploadFiles RepositoryID 요청 정보 확인 필요";
                return Content(JsonConvert.SerializeObject(result), "application/json");
            }

            var saveFileName = string.IsNullOrWhiteSpace(Request.Query["FileName"]) ? "" : Request.Query["FileName"].ToString();
            var comment = Request.Query["Comment"].ToString();
            var customPath1 = Request.Query["CustomPath1"].ToString();
            var customPath2 = Request.Query["CustomPath2"].ToString();
            var customPath3 = Request.Query["CustomPath3"].ToString();
            var responseType = string.IsNullOrWhiteSpace(Request.Query["responseType"]) ? "callback" : Request.Query["responseType"].ToString();
            var userID = string.IsNullOrWhiteSpace(Request.Query["UserID"]) ? "" : Request.Query["UserID"].ToString();
            var callback = string.IsNullOrWhiteSpace(Request.Query["Callback"]) ? "" : Request.Query["Callback"].ToString();
            var stringBuilder = new StringBuilder(512);
            var scriptStart = "<script type='text/javascript'>";
            var scriptEnd = "</script>";

            if (IsSafeRelativePath(customPath1) == false || IsSafeRelativePath(customPath2) == false || IsSafeRelativePath(customPath3) == false)
            {
                result.Message = "UploadFiles CustomPath 요청 정보 확인 필요";
                return Content(JsonConvert.SerializeObject(result), "application/json");
            }

            var policyTime = DateTime.Now;
            if (Request.HasFormContentType == true)
            {
                ArgumentNullException.ThrowIfNull(files);

                string?[] fileNames = [saveFileName, .. files.Select(p => p?.FileName)];
                if (HasUnsafeFileName(fileNames) == true)
                {
                    logger.Warning("[{LogCategory}] 허용되지 않는 업로드 파일명, RepositoryID: {RepositoryID}, FileNames: {@FileNames}", "StorageController/UploadFiles", repositoryID, fileNames);
                    if (responseType == "json")
                    {
                        result.Message = "UploadFiles 파일명 확인 필요";
                        return Content(JsonConvert.SerializeObject(result), "application/json");
                    }

                    stringBuilder.AppendLine(scriptStart);
                    stringBuilder.AppendLine("alert('업로드 파일명을 확인해야 합니다');");
                    stringBuilder.AppendLine("history.go(-1);");
                    stringBuilder.AppendLine(scriptEnd);
                    return Content(stringBuilder.ToString(), "text/html", Encoding.UTF8);
                }

                if (HasDisallowedExtension(repository.UploadExtensions, fileNames) == true)
                {
                    if (responseType == "json")
                    {
                        result.Message = "UploadFiles 업로드할 수 없는 파일 확장자입니다";
                        return Content(JsonConvert.SerializeObject(result), "application/json");
                    }

                    stringBuilder.AppendLine(scriptStart);
                    stringBuilder.AppendLine("alert('업로드할 수 없는 파일 확장자입니다');");
                    stringBuilder.AppendLine("history.go(-1);");
                    stringBuilder.AppendLine(scriptEnd);
                    return Content(stringBuilder.ToString(), "text/html", Encoding.UTF8);
                }

                foreach (var file in files)
                {
                    if (file == null || file.Length == 0)
                    {
                        stringBuilder.AppendLine(scriptStart);
                        stringBuilder.AppendLine("alert('업로드 파일을 확인 할 수 없습니다');");
                        stringBuilder.AppendLine("history.go(-1);");
                        stringBuilder.AppendLine(scriptEnd);
                        return Content(stringBuilder.ToString(), "text/html", Encoding.UTF8);
                    }
                    else
                    {
                        if (repository.UploadSizeLimit < file.Length)
                        {
                            stringBuilder.AppendLine(scriptStart);
                            stringBuilder.AppendLine("alert('" + repository.UploadSizeLimit.ToCurrencyString() + "이상 업로드 할 수 없습니다');");
                            stringBuilder.AppendLine("history.go(-1);");
                            stringBuilder.AppendLine(scriptEnd);
                            return Content(stringBuilder.ToString(), "text/html", Encoding.UTF8);
                        }
                    }
                }

                var repositoryManager = new RepositoryManager();
                repositoryManager.PersistenceDirectoryPath = repositoryManager.GetPhysicalPath(repository, customPath1, customPath2, customPath3, policyTime);
                var relativeDirectoryPath = repositoryManager.GetRelativePath(repository, customPath1, customPath2, customPath3, policyTime);
                var relativeDirectoryUrlPath = string.IsNullOrWhiteSpace(relativeDirectoryPath) ? "" : relativeDirectoryPath;
                relativeDirectoryUrlPath = relativeDirectoryUrlPath.Length <= 1 ? "" : relativeDirectoryUrlPath.SubstringSafe(relativeDirectoryUrlPath.Length - 1) == "/" ? relativeDirectoryUrlPath : relativeDirectoryUrlPath + "/";
                var policyPath = repositoryManager.GetPolicyPath(repository, policyTime);

                var storageProvider = storageProviderFactory.Create(repository, customPath1, customPath2, customPath3, policyTime);

                if (storageProvider == null)
                {
                    var errorText = $"ApplicationID: {repository.ApplicationID}, RepositoryID: {repository.RepositoryID}, StorageType: {repository.StorageType} 확인 필요";
                    logger.Warning("[{LogCategory}] " + errorText, "StorageController/UploadFiles");
                    return BadRequest(errorText);
                }

                if (repository.IsMultiUpload == true)
                {
                    if (repository.IsFileUploadDownloadOnly == true)
                    {
                        result.RemainingCount = repository.UploadCount;
                    }
                    else
                    {
                        List<RepositoryItems>? items;
                        if (repository.IsLocalDbFileManaged == true)
                        {
                            items = ModuleExtensions.ExecuteMetaSQL<RepositoryItems>(repository, "STR.SLT010.LD01", new
                            {
                                ApplicationID = applicationID,
                                BusinessID = businessID,
                                RepositoryID = repositoryID,
                                DependencyID = dependencyID
                            });
                        }
                        else
                        {
                            items = await moduleApiClient.GetRepositoryItems(applicationID, repositoryID, dependencyID, businessID);
                        }

                        if ((items?.Count ?? 0) + files.Count > repository.UploadCount)
                        {
                            stringBuilder.AppendLine(scriptStart);
                            stringBuilder.AppendLine("alert('" + $"{repository.UploadCount} 건 이상 파일 업로드 할 수 없습니다');");
                            stringBuilder.AppendLine("history.go(-1);");
                            stringBuilder.AppendLine(scriptEnd);
                            return Content(stringBuilder.ToString(), "text/html", Encoding.UTF8);
                        }

                        result.RemainingCount = repository.UploadCount - (items == null ? files.Count : items.Count + files.Count);
                    }
                }
                else
                {
                    if (repository.IsFileUploadDownloadOnly == true)
                    {
                        result.RemainingCount = repository.UploadCount;
                    }
                    else
                    {
                        List<RepositoryItems>? items;
                        if (repository.IsLocalDbFileManaged == true)
                        {
                            items = ModuleExtensions.ExecuteMetaSQL<RepositoryItems>(repository, "STR.SLT010.LD01", new
                            {
                                ApplicationID = applicationID,
                                BusinessID = businessID,
                                RepositoryID = repositoryID,
                                DependencyID = dependencyID
                            });
                        }
                        else
                        {
                            items = await moduleApiClient.GetRepositoryItems(applicationID, repositoryID, dependencyID, businessID);
                        }

                        if (items != null && items.Count > 0)
                        {
                            foreach (var item in items)
                            {
                                string deleteFileName;
                                if (repository.IsFileNameEncrypt == true)
                                {
                                    deleteFileName = item.ItemID;
                                }
                                else
                                {
                                    deleteFileName = item.FileName;
                                }

                                switch (StorageTypes.Normalize(repository.StorageType))
                                {
                                    case "AzureBlob":
                                    case "AwsS3":
                                    case "GoogleCloudStorage":
                                        var blobID = ToRelativeUrlPath(repositoryManager.GetRelativePath(repository, item)) + deleteFileName;
                                        await storageProvider.DeleteAsync(blobID);
                                        break;
                                    case "FileSystem":
                                        new RepositoryManager { PersistenceDirectoryPath = repositoryManager.GetRepositoryItemPath(repository, item) }.Delete(deleteFileName);
                                        break;
                                    default:
                                        var errorText = $"ApplicationID: {repository.ApplicationID}, RepositoryID: {repository.RepositoryID}, StorageType: {repository.StorageType} 확인 필요";
                                        logger.Warning("[{LogCategory}] " + errorText, "StorageController/UploadFile");
                                        return BadRequest(errorText);
                                }

                                if (repository.IsLocalDbFileManaged == true)
                                {
                                    ModuleExtensions.ExecuteMetaSQL(ReturnType.NonQuery, repository, "STR.SLT010.DD01", new
                                    {
                                        ApplicationID = applicationID,
                                        item.BusinessID,
                                        RepositoryID = repositoryID,
                                        item.ItemID
                                    });
                                }
                                else
                                {
                                    await moduleApiClient.DeleteRepositoryItem(applicationID, repositoryID, item.ItemID, item.BusinessID);
                                }
                            }
                        }
                    }
                }

                var sortingNo = 1;
                foreach (var file in files)
                {
                    var fileUploadResult = new FileUploadResult
                    {
                        Result = false
                    };
                    if (file == null)
                    {
                        result.Message = "업로드 파일 정보 없음";
                    }
                    else
                    {
                        var streamToUpload = new MemoryStream();
                        try
                        {
                            var absolutePath = "";
                            var relativePath = "";
                            var fileName = string.IsNullOrWhiteSpace(saveFileName) ? file.FileName : saveFileName;
                            var extension = Path.GetExtension(fileName);
                            if (string.IsNullOrWhiteSpace(extension))
                            {
                                extension = Path.GetExtension(file.FileName);
                            }

                            var repositoryItem = new RepositoryItems
                            {
                                ItemID = repository.IsFileNameEncrypt == true ? sequentialIdGenerator.NewId().ToString("N") : fileName,
                                ApplicationID = applicationID,
                                BusinessID = businessID,
                                SortingNo = sortingNo,
                                Comment = comment,
                                FileName = fileName,
                                Extension = extension,
                                MimeType = GetMimeType(fileName),
                                Size = file.Length,
                                RepositoryID = repositoryID,
                                DependencyID = dependencyID,
                                CustomPath1 = customPath1,
                                CustomPath2 = customPath2,
                                CustomPath3 = customPath3,
                                PolicyPath = policyPath,
                                CreatedMemberNo = userID,
                                CreatedAt = DateTime.Now
                            };
                            await using (var fileStream = file.OpenReadStream())
                            {
                                await fileStream.CopyToAsync(streamToUpload);
                            }

                            if (repository.UploadTypeID == "Profile" && !string.IsNullOrWhiteSpace(repository.UploadOptions))
                            {
                                var uploadOptions = ParseUploadOptions(repository.UploadOptions);
                                if (IsImagePixelLimitExceeded(streamToUpload) == true)
                                {
                                    fileUploadResult.Message = string.Format("이미지 해상도가 허용 범위({0:N0} 픽셀)를 초과했습니다", ModuleConfiguration.MaxImagePixels);
                                    result.FileUploadResults.Add(fileUploadResult);
                                    sortingNo++;
                                    continue;
                                }

                                bool hasThumbnailX = uploadOptions.TryGetValue("ThumbnailX", out int thumbnailX);
                                bool hasThumbnailY = uploadOptions.TryGetValue("ThumbnailY", out int thumbnailY);
                                if (hasThumbnailX == true || hasThumbnailY == true)
                                {
                                    thumbnailX = thumbnailX > 0 ? thumbnailX : int.MaxValue;
                                    thumbnailY = thumbnailY > 0 ? thumbnailY : int.MaxValue;

                                    streamToUpload.Position = 0;
                                    using var thumbnailStream = ResizeImage(streamToUpload, thumbnailX, thumbnailY);

                                    if (thumbnailStream != null)
                                    {
                                        var thumbnailFileName = $"{repositoryItem.ItemID}_thumbnail";
                                        thumbnailStream.Position = 0;
                                        await storageProvider.UploadAsync(thumbnailFileName, thumbnailStream, repositoryItem.MimeType);
                                    }
                                }

                                bool hasResizeX = uploadOptions.TryGetValue("ResizeX", out int resizeX);
                                bool hasResizeY = uploadOptions.TryGetValue("ResizeY", out int resizeY);
                                if (hasResizeX == true || hasResizeY == true)
                                {
                                    resizeX = resizeX > 0 ? resizeX : int.MaxValue;
                                    resizeY = resizeY > 0 ? resizeY : int.MaxValue;

                                    streamToUpload.Position = 0;
                                    var resizedStream = ResizeImage(streamToUpload, resizeX, resizeY);
                                    if (resizedStream != null)
                                    {
                                        streamToUpload = resizedStream;
                                        repositoryItem.Size = streamToUpload.Length;
                                    }
                                }
                            }

                            switch (StorageTypes.Normalize(repository.StorageType))
                            {
                                case "AzureBlob":
                                case "AwsS3":
                                case "GoogleCloudStorage":
                                    var blobID = relativeDirectoryUrlPath + repositoryItem.ItemID;

                                    if (repository.IsFileNameEncrypt == false && repository.IsFileOverWrite == false)
                                    {
                                        blobID = await storageProvider.GetDuplicateCheckUniqueFileName(blobID);
                                        repositoryItem.ItemID = blobID;
                                        repositoryItem.FileName = blobID;
                                    }

                                    var (creationTime, lastWriteTime) = await storageProvider.UploadAsync(repositoryItem.ItemID, streamToUpload, repositoryItem.MimeType);

                                    repositoryItem.PhysicalPath = "";
                                    repositoryItem.MD5 = GetStreamMD5Hash(streamToUpload);
                                    repositoryItem.CreationTime = creationTime;
                                    repositoryItem.LastWriteTime = lastWriteTime;

                                    repositoryItem.RelativePath = relativePath;
                                    repositoryItem.AbsolutePath = absolutePath;
                                    break;
                                case "FileSystem":
                                    var itemPhysicalPath = repositoryManager.GetSavePath(repositoryItem.ItemID);

                                    if (repository.IsFileNameEncrypt == false && repository.IsFileOverWrite == false)
                                    {
                                        itemPhysicalPath = repositoryManager.GetDuplicateCheckUniqueFileName(itemPhysicalPath);
                                        var renewFileInfo = new FileInfo(itemPhysicalPath);
                                        var renewFileName = renewFileInfo.Name;
                                        repositoryItem.ItemID = renewFileName;
                                        repositoryItem.FileName = renewFileName;
                                    }

                                    using (var saveFileStream = new FileStream(itemPhysicalPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                                    {
                                        streamToUpload.Position = 0;
                                        await streamToUpload.CopyToAsync(saveFileStream);
                                    }

                                    if (repository.IsKeepFileExtension == true)
                                    {
                                        itemPhysicalPath += extension;
                                        using var keepFileStream = new FileStream(itemPhysicalPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
                                        streamToUpload.Position = 0;
                                        await streamToUpload.CopyToAsync(keepFileStream);
                                    }

                                    var fileInfo = new FileInfo(itemPhysicalPath);
                                    repositoryItem.PhysicalPath = itemPhysicalPath;
                                    repositoryItem.MD5 = GetFileMD5Hash(itemPhysicalPath);
                                    repositoryItem.CreationTime = fileInfo.CreationTime;
                                    repositoryItem.LastWriteTime = fileInfo.LastWriteTime;

                                    if (repository.IsVirtualPath == true)
                                    {
                                        relativePath = $"/{ModuleConfiguration.ModuleID}/{repository.ApplicationID}/{repository.RepositoryID}/";
                                        relativePath = relativePath + relativeDirectoryUrlPath + repositoryItem.ItemID;

                                        absolutePath = ModuleConfiguration.FileServerUrl + relativePath;
                                    }
                                    else
                                    {
                                        relativePath = $"/http-download-file?repositoryID={repositoryItem.RepositoryID}&itemID={repositoryItem.ItemID}&applicationID={repositoryItem.ApplicationID}";
                                        relativePath = $"{Request.Path.Value?.Replace("/upload-file", "")}{relativePath}";
                                        absolutePath = ModuleConfiguration.FileServerUrl + relativePath;
                                    }

                                    repositoryItem.RelativePath = relativePath;
                                    repositoryItem.AbsolutePath = absolutePath;
                                    break;
                                default:
                                    var errorText = $"ApplicationID: {repository.ApplicationID}, RepositoryID: {repository.RepositoryID}, StorageType: {repository.StorageType} 확인 필요";
                                    logger.Warning("[{LogCategory}] " + errorText, "StorageController/UploadFile");
                                    return BadRequest(errorText);
                            }

                            var isDataUpsert = false;
                            if (repository.IsFileUploadDownloadOnly == true)
                            {
                                isDataUpsert = true;
                            }
                            else
                            {
                                if (repository.IsLocalDbFileManaged == true)
                                {
                                    isDataUpsert = ModuleExtensions.ExecuteMetaSQL(ReturnType.NonQuery, repository, "STR.SLT010.MD01", repositoryItem) > 0;
                                }
                                else
                                {
                                    isDataUpsert = await moduleApiClient.UpsertRepositoryItem(repositoryItem);
                                }
                            }

                            if (isDataUpsert == true)
                            {
                                fileUploadResult.ItemID = repositoryItem.ItemID;
                                fileUploadResult.Result = true;
                            }
                            else
                            {
                                fileUploadResult.Message = "UpsertRepositoryItem 데이터 거래 오류";
                                logger.Error("[{LogCategory}] " + $"{result.Message} - {JsonConvert.SerializeObject(repositoryItem)}", "StorageController/UploadFiles");
                            }
                        }
                        catch (Exception exception)
                        {
                            fileUploadResult.Message = exception.Message;
                        }
                        finally
                        {
                            streamToUpload.Close();
                            streamToUpload.Dispose();
                        }
                    }

                    result.FileUploadResults.Add(fileUploadResult);
                    sortingNo++;
                }

                result.Result = true;
            }
            else
            {
                stringBuilder.AppendLine(scriptStart);
                stringBuilder.AppendLine("alert('잘못된 파일 업로드 요청');");
                stringBuilder.AppendLine("history.go(-1);");
                stringBuilder.AppendLine(scriptEnd);
                return Content(stringBuilder.ToString(), "text/html", Encoding.UTF8);
            }

            if (repository.IsFileUploadDownloadOnly == true)
            {
                if (responseType == "callback")
                {
                    stringBuilder.AppendLine(scriptStart);
                    stringBuilder.AppendLine("var elementID = " + ToScriptString(elementID) + ";");
                    stringBuilder.AppendLine("var callback = " + ToScriptString(callback) + ";");
                    stringBuilder.AppendLine("var repositoryID = " + ToScriptString(repositoryID) + ";");
                    stringBuilder.AppendLine("var repositoryItems = [];");

                    stringBuilder.AppendLine("parent.postMessage({action: 'upload-files', elementID: elementID, callback: callback, repositoryID: repositoryID, repositoryItems: repositoryItems}, " + ToScriptString(RepositoryAccess.GetPostMessageTargetOrigin(HttpContext)) + ");");
                    stringBuilder.AppendLine(scriptEnd);

                    return Content(stringBuilder.ToString(), "text/html", Encoding.UTF8);
                }
                else if (responseType == "json")
                {
                    Response.Headers.Append("Access-Control-Expose-Headers", "FileModelType, FileResult");
                    Response.Headers.Append("FileModelType", "MultiFileItemResult");
                    Response.Headers.Append("FileResult", Convert.ToBase64String(Encoding.UTF8.GetBytes("[]")));
                    Response.Headers.Append("X-Frame-Options", ModuleConfiguration.XFrameOptions);
                    Response.Headers.Append("Content-Security-Policy", ModuleConfiguration.ContentSecurityPolicy);
                    return Content(JsonConvert.SerializeObject(result), "application/json");
                }
                else
                {
                    return Content("", "text/html", Encoding.UTF8);
                }
            }
            else
            {
                List<RepositoryItems>? repositoryItems;
                if (repository.IsLocalDbFileManaged == true)
                {
                    repositoryItems = ModuleExtensions.ExecuteMetaSQL<RepositoryItems>(repository, "STR.SLT010.LD01", new
                    {
                        ApplicationID = applicationID,
                        BusinessID = businessID,
                        RepositoryID = repositoryID,
                        DependencyID = dependencyID
                    });
                }
                else
                {
                    repositoryItems = await moduleApiClient.GetRepositoryItems(applicationID, repositoryID, dependencyID, businessID);
                }

                if (repositoryItems != null && repositoryItems.Count > 0 && !string.IsNullOrWhiteSpace(callback))
                {
                    if (responseType == "callback")
                    {
                        stringBuilder.AppendLine(scriptStart);
                        stringBuilder.AppendLine("var elementID = " + ToScriptString(elementID) + ";");
                        stringBuilder.AppendLine("var callback = " + ToScriptString(callback) + ";");
                        stringBuilder.AppendLine("var repositoryID = " + ToScriptString(repositoryID) + ";");
                        stringBuilder.AppendLine("var repositoryItems = [];");

                        for (var i = 0; i < repositoryItems.Count; i++)
                        {
                            var item = repositoryItems[i];
                            var entity = new
                            {
                                item.ItemID,
                                item.RepositoryID,
                                item.DependencyID,
                                item.FileName,
                                item.SortingNo,
                                item.AbsolutePath,
                                item.RelativePath,
                                item.Extension,
                                item.Size,
                                item.MimeType,
                                item.CustomPath1,
                                item.CustomPath2,
                                item.CustomPath3,
                                item.PolicyPath,
                                item.MD5
                            };

                            stringBuilder.AppendLine("repositoryItems.push(" + Extensions.JsonConverter.Serialize(entity) + ");");
                        }

                        stringBuilder.AppendLine("parent.postMessage({action: 'upload-files', elementID: elementID, callback: callback, repositoryID: repositoryID, repositoryItems: repositoryItems}, " + ToScriptString(RepositoryAccess.GetPostMessageTargetOrigin(HttpContext)) + ");");
                        stringBuilder.AppendLine(scriptEnd);

                        return Content(stringBuilder.ToString(), "text/html", Encoding.UTF8);
                    }
                    else if (responseType == "json")
                    {
                        var entitys = new List<dynamic>();
                        for (var i = 0; i < repositoryItems.Count; i++)
                        {
                            var item = repositoryItems[i];
                            var entity = new
                            {
                                item.ItemID,
                                item.RepositoryID,
                                item.DependencyID,
                                item.FileName,
                                item.SortingNo,
                                item.AbsolutePath,
                                item.RelativePath,
                                item.Extension,
                                item.Size,
                                item.MimeType,
                                item.CustomPath1,
                                item.CustomPath2,
                                item.CustomPath3,
                                item.PolicyPath,
                                item.MD5
                            };

                            entitys.Add(entity);
                        }

                        Response.Headers.Append("Access-Control-Expose-Headers", "FileModelType, FileResult");
                        Response.Headers.Append("FileModelType", "MultiFileItemResult");
                        Response.Headers.Append("FileResult", Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(entitys))));
                        Response.Headers.Append("X-Frame-Options", ModuleConfiguration.XFrameOptions);
                        Response.Headers.Append("Content-Security-Policy", ModuleConfiguration.ContentSecurityPolicy);
                        return Content(JsonConvert.SerializeObject(result), "application/json");
                    }
                    else
                    {
                        return Content("", "text/html", Encoding.UTF8);
                    }
                }
                else
                {
                    stringBuilder.AppendLine(scriptStart);
                    stringBuilder.AppendLine("alert('업로드 파일 정보 요청 확인 필요');");
                    stringBuilder.AppendLine("history.go(-1);");
                    stringBuilder.AppendLine(scriptEnd);
                    return Content(stringBuilder.ToString(), "text/html", Encoding.UTF8);
                }
            }
        }

        [HttpPost("[action]")]
        public async Task<ActionResult> DownloadFile([FromBody] DownloadRequest downloadRequest)
        {
            _ = NotFound();

            var downloadResult = new DownloadResult
            {
                Result = false
            };

            ArgumentNullException.ThrowIfNull(downloadRequest);
            var applicationID = downloadRequest.ApplicationID;
            var repositoryID = downloadRequest.RepositoryID;
            var itemID = downloadRequest.ItemID;
            var businessID = downloadRequest.BusinessID;
            var disposition = downloadRequest.Disposition;
            ActionResult result;

            if (string.IsNullOrWhiteSpace(applicationID) || string.IsNullOrWhiteSpace(repositoryID) || string.IsNullOrWhiteSpace(itemID))
            {
                downloadResult.Message = "DownloadFile RepositoryID 또는 ItemID 필수 요청 정보 필요";
                result = StatusCode(StatusCodes.Status400BadRequest, downloadResult.Message);
                return result;
            }

            var repository = moduleApiClient.GetRepository(applicationID, repositoryID);
            if (repository == null)
            {
                downloadResult.Message = "DownloadFile RepositoryID 요청 정보 확인 필요";
                result = StatusCode(StatusCodes.Status400BadRequest, downloadResult.Message);
                return result;
            }

            if (await RepositoryAccess.IsAllowedDownloadAsync(HttpContext, repository.AccessMethod) == false)
            {
                return BadRequest();
            }

            string inlineYN = disposition.ToStringSafe().IndexOf("inline") > -1 ? "Y" : "N";
            switch (StorageTypes.Normalize(repository.StorageType))
            {
                case "AzureBlob":
                case "AwsS3":
                case "GoogleCloudStorage":
                    result = await ExecuteObjectFileDownload(downloadResult, applicationID, repositoryID, itemID, businessID, inlineYN);
                    break;
                case "FileSystem":
                    result = await ExecuteFileDownload(downloadResult, applicationID, repositoryID, itemID, businessID, inlineYN);
                    break;
                default:
                    var errorText = $"ApplicationID: {repository.ApplicationID}, RepositoryID: {repository.RepositoryID}, StorageType: {repository.StorageType} 확인 필요";
                    logger.Warning("[{LogCategory}] " + errorText, "StorageController/DownloadFile");
                    return BadRequest(errorText);
            }

            if (TryNormalizeDisposition(disposition, out var safeDisposition) == false)
            {
                return BadRequest("Content-Disposition 확인 필요");
            }

            if (!string.IsNullOrWhiteSpace(safeDisposition))
            {
                Response.Headers.ContentDisposition = safeDisposition;
            }

            Response.Headers.Append("Access-Control-Expose-Headers", "FileModelType, FileResult");
            Response.Headers.Append("FileModelType", "DownloadResult");
            Response.Headers.Append("FileResult", Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(downloadResult))));
            Response.Headers.Append("X-Frame-Options", ModuleConfiguration.XFrameOptions);
            Response.Headers.Append("Content-Security-Policy", ModuleConfiguration.ContentSecurityPolicy);
            return result;
        }

        [HttpGet("[action]")]
        public async Task<ActionResult> HttpDownloadFile(string applicationID, string repositoryID, string itemID, string? fileMD5, string? tokenID, string? businessID, string? disposition)
        {
            _ = NotFound();

            var downloadResult = new DownloadResult
            {
                Result = false
            };
            ActionResult result;

            if (string.IsNullOrWhiteSpace(applicationID) || string.IsNullOrWhiteSpace(repositoryID) || string.IsNullOrWhiteSpace(itemID))
            {
                downloadResult.Message = "HttpDownloadFile RepositoryID 또는 ItemID 필수 요청 정보 필요";
                result = StatusCode(StatusCodes.Status400BadRequest, downloadResult.Message);
                return result;
            }

            var repository = moduleApiClient.GetRepository(applicationID, repositoryID);
            if (repository == null)
            {
                downloadResult.Message = "HttpDownloadFile RepositoryID 요청 정보 확인 필요";
                result = StatusCode(StatusCodes.Status400BadRequest, downloadResult.Message);
                return result;
            }

            if (await RepositoryAccess.IsAllowedDownloadAsync(HttpContext, repository.AccessMethod) == false)
            {
                return BadRequest();
            }

            string inlineYN = disposition.ToStringSafe().IndexOf("inline") > -1 ? "Y" : "N";
            switch (StorageTypes.Normalize(repository.StorageType))
            {
                case "AzureBlob":
                case "AwsS3":
                case "GoogleCloudStorage":
                    result = await ExecuteObjectFileDownload(downloadResult, applicationID, repositoryID, itemID, businessID.ToStringSafe(), inlineYN);
                    break;
                case "FileSystem":
                    result = await ExecuteFileDownload(downloadResult, applicationID, repositoryID, itemID, businessID.ToStringSafe(), inlineYN);
                    break;
                default:
                    var errorText = $"ApplicationID: {repository.ApplicationID}, RepositoryID: {repository.RepositoryID}, StorageType: {repository.StorageType} 확인 필요";
                    logger.Warning("[{LogCategory}] " + errorText, "StorageController/http-download-file");
                    return BadRequest(errorText);
            }

            if (TryNormalizeDisposition(disposition, out var safeDisposition) == false)
            {
                return BadRequest("Content-Disposition 확인 필요");
            }

            if (!string.IsNullOrWhiteSpace(safeDisposition))
            {
                Response.Headers.ContentDisposition = safeDisposition;
            }

            Response.Headers.Append("Access-Control-Expose-Headers", "FileModelType, FileResult");
            Response.Headers.Append("FileModelType", "DownloadResult");
            Response.Headers.Append("FileResult", Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(downloadResult))));
            Response.Headers.Append("X-Frame-Options", ModuleConfiguration.XFrameOptions);
            Response.Headers.Append("Content-Security-Policy", ModuleConfiguration.ContentSecurityPolicy);
            return result;
        }

        [HttpGet("[action]")]
        public async Task<ActionResult> VirtualDownloadFile(string applicationID, string repositoryID, string fileName, string? subDirectory, string? disposition)
        {
            _ = NotFound();

            var downloadResult = new DownloadResult
            {
                Result = false
            };
            ActionResult result;
            if (string.IsNullOrWhiteSpace(repositoryID) || string.IsNullOrWhiteSpace(fileName))
            {
                downloadResult.Message = "VirtualDownloadFile RepositoryID 또는 fileName 필수 요청 정보 필요";
                result = StatusCode(StatusCodes.Status400BadRequest, downloadResult.Message);
                return result;
            }

            if (IsSafeRelativePath(fileName) == false || IsSafeRelativePath(subDirectory) == false)
            {
                downloadResult.Message = "VirtualDownloadFile 파일 경로 확인 필요";
                return BadRequest(downloadResult.Message);
            }

            var repository = moduleApiClient.GetRepository(applicationID, repositoryID);
            if (repository == null)
            {
                downloadResult.Message = "VirtualDownloadFile RepositoryID 요청 정보 확인 필요";
                result = StatusCode(StatusCodes.Status400BadRequest, downloadResult.Message);
                return result;
            }

            if (await RepositoryAccess.IsAllowedDownloadAsync(HttpContext, repository.AccessMethod) == false)
            {
                return BadRequest();
            }

            result = await VirtualFileDownload(downloadResult, applicationID, repositoryID, fileName, subDirectory);

            if (!string.IsNullOrWhiteSpace(disposition))
            {
                Response.Headers.ContentDisposition = disposition;
            }

            Response.Headers.Append("Access-Control-Expose-Headers", "FileModelType, FileResult");
            Response.Headers.Append("FileModelType", "DownloadResult");
            Response.Headers.Append("FileResult", Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(downloadResult))));
            Response.Headers.Append("X-Frame-Options", ModuleConfiguration.XFrameOptions);
            Response.Headers.Append("Content-Security-Policy", ModuleConfiguration.ContentSecurityPolicy);
            return result;
        }

        [HttpGet("[action]")]
        [HttpDelete("[action]")]
        public async Task<ActionResult> VirtualDeleteFile(string applicationID, string repositoryID, string fileName, string subDirectory)
        {
            ActionResult result = NotFound();

            var deleteResult = new DeleteResult
            {
                Result = false
            };

            if (HttpContext.IsAllowAuthorization() == false)
            {
                return BadRequest();
            }

            if (HttpMethods.IsGet(Request.Method) == true && string.Equals(Request.Headers["Sec-Fetch-Site"].ToString(), "cross-site", StringComparison.OrdinalIgnoreCase) == true)
            {
                logger.Warning("[{LogCategory}] 다른 사이트에서 보낸 GET 삭제 요청 차단, RepositoryID: {RepositoryID}, FileName: {FileName}", "StorageController/VirtualDeleteFile", repositoryID, fileName);
                return BadRequest("VirtualDeleteFile 다른 사이트의 GET 삭제 요청은 허용하지 않습니다");
            }

            if (string.IsNullOrWhiteSpace(repositoryID) || string.IsNullOrWhiteSpace(fileName))
            {
                deleteResult.Message = "VirtualDeleteFile RepositoryID 또는 fileName 필수 요청 정보 필요";
                result = StatusCode(StatusCodes.Status400BadRequest, deleteResult.Message);
                return result;
            }

            if (IsSafeRelativePath(fileName) == false || IsSafeRelativePath(subDirectory) == false)
            {
                logger.Warning("[{LogCategory}] 파일 경로 확인 필요, RepositoryID: {RepositoryID}, FileName: {FileName}, SubDirectory: {SubDirectory}", "StorageController/VirtualDeleteFile", repositoryID, fileName, subDirectory);
                return BadRequest("VirtualDeleteFile 파일 경로 확인 필요");
            }

            var repository = moduleApiClient.GetRepository(applicationID, repositoryID);
            if (repository == null)
            {
                deleteResult.Message = "VirtualDeleteFile RepositoryID 요청 정보 확인 필요";
                result = StatusCode(StatusCodes.Status400BadRequest, deleteResult.Message);
                return result;
            }

            if (string.IsNullOrWhiteSpace(repositoryID) || string.IsNullOrWhiteSpace(fileName))
            {
                deleteResult.Message = "VirtualDeleteFile RepositoryID 또는 fileName 필수 요청 정보 필요";
                result = StatusCode(StatusCodes.Status400BadRequest, deleteResult.Message);
                return result;
            }

            if (repository.IsVirtualPath == false)
            {
                deleteResult.Message = "Virtual 작업 지원 안함";
                result = StatusCode(StatusCodes.Status400BadRequest, deleteResult.Message);
                return result;
            }

            switch (StorageTypes.Normalize(repository.StorageType))
            {
                case "AzureBlob":
                case "AwsS3":
                case "GoogleCloudStorage":
                    var storageProvider = storageProviderFactory.Create(repository, "", "", "");
                    if (storageProvider == null)
                    {
                        var errorText = $"ApplicationID: {repository.ApplicationID}, RepositoryID: {repository.RepositoryID}, StorageType: {repository.StorageType} 확인 필요";
                        logger.Warning("[{LogCategory}] " + errorText, "StorageController/VirtualDeleteFile");
                        result = BadRequest(errorText);
                        return result;
                    }

                    var blobID = (!string.IsNullOrWhiteSpace(applicationID) ? applicationID + "/" : "") + (!string.IsNullOrWhiteSpace(subDirectory) ? subDirectory + "/" : "") + fileName;
                    if (await storageProvider.FileExistsAsync(blobID) == true)
                    {
                        await storageProvider.DeleteAsync(blobID);
                        deleteResult.Result = true;
                    }
                    else
                    {
                        result = NotFound();
                        deleteResult.Message = $"파일을 찾을 수 없습니다. FileID - '{blobID}'";
                    }

                    break;
                case "FileSystem":
                    var persistenceDirectoryPath = repository.PhysicalPath;
                    if (!string.IsNullOrWhiteSpace(applicationID))
                    {
                        persistenceDirectoryPath = PathExtensions.Combine(repository.PhysicalPath, applicationID);
                    }

                    var childPath = string.IsNullOrWhiteSpace(subDirectory) ? fileName : Path.Combine(subDirectory, fileName);
                    if (StoragePathGuard.TryResolveChildPath(persistenceDirectoryPath, childPath, out var filePath) == false)
                    {
                        return BadRequest("VirtualDeleteFile 파일 경로 확인 필요");
                    }

                    try
                    {
                        if (System.IO.File.Exists(filePath) == true)
                        {
                            System.IO.File.Delete(filePath);
                            deleteResult.Result = true;
                        }
                        else
                        {
                            result = NotFound();
                            deleteResult.Message = $"파일을 찾을 수 없습니다. fileName - '{fileName}', subDirectory - '{subDirectory}'";
                        }
                    }
                    catch (Exception exception)
                    {
                        result = StatusCode(StatusCodes.Status500InternalServerError, exception.ToMessage());
                        deleteResult.Message = $"파일을 삭제 중 오류가 발생했습니다. fileName - '{fileName}', subDirectory - '{subDirectory}', message - '{exception.Message}'";
                        logger.Error("[{LogCategory}] " + $"{deleteResult.Message} - {exception.ToMessage()}", "StorageController/VirtualFileDownload");
                    }
                    break;
            }

            if (deleteResult.Result == true)
            {
                result = Content(JsonConvert.SerializeObject(deleteResult), "application/json");
            }

            Response.Headers.Append("Access-Control-Expose-Headers", "FileModelType, FileResult");
            Response.Headers.Append("FileModelType", "DeleteResult");
            Response.Headers.Append("FileResult", Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(deleteResult))));
            Response.Headers.Append("X-Frame-Options", ModuleConfiguration.XFrameOptions);
            Response.Headers.Append("Content-Security-Policy", ModuleConfiguration.ContentSecurityPolicy);
            return result;
        }

        [HttpGet("[action]")]
        public string GetRepositorys()
        {
            var result = "";
            try
            {
                if (ModuleConfiguration.FileRepositorys != null)
                {
                    var repositorys = JArray.FromObject(ModuleConfiguration.FileRepositorys);
                    foreach (var repository in repositorys.OfType<JObject>())
                    {
                        foreach (var propertyName in s_secretRepositoryProperties)
                        {
                            repository[propertyName] = "";
                        }
                    }

                    result = repositorys.ToString(Formatting.None);
                }
            }
            catch (Exception exception)
            {
                logger.Error("[{LogCategory}] " + exception.ToMessage(), "StorageController/GetRepositorys");
            }

            return result;
        }

        [HttpGet("[action]")]
        public async Task<ActionResult> RemoveItem(string applicationID, string repositoryID, string itemID, string businessID)
        {
            var jsonContentResult = new JsonContentResult
            {
                Result = false
            };

            if (string.IsNullOrWhiteSpace(applicationID) || string.IsNullOrWhiteSpace(repositoryID) || string.IsNullOrWhiteSpace(itemID))
            {
                jsonContentResult.Message = "RemoveItem RepositoryID 또는 ItemID 필수 요청 정보 필요";
                return Content(JsonConvert.SerializeObject(jsonContentResult), "application/json");
            }

            var repository = moduleApiClient.GetRepository(applicationID, repositoryID);
            if (repository == null)
            {
                jsonContentResult.Message = "RemoveItem RepositoryID 요청 정보 확인 필요";
                return Content(JsonConvert.SerializeObject(jsonContentResult), "application/json");
            }

            try
            {
                RepositoryItems? repositoryItem = null;
                if (repository.IsLocalDbFileManaged == true)
                {
                    var items = ModuleExtensions.ExecuteMetaSQL<RepositoryItems>(repository, "STR.SLT010.GD01", new
                    {
                        ApplicationID = applicationID,
                        BusinessID = businessID,
                        RepositoryID = repositoryID,
                        ItemID = itemID
                    });

                    if (items != null && items.Count > 0)
                    {
                        repositoryItem = items[0];
                    }
                }
                else
                {
                    repositoryItem = await moduleApiClient.GetRepositoryItem(applicationID, repositoryID, itemID, businessID);
                }

                if (repositoryItem != null)
                {
                    var repositoryManager = new RepositoryManager();
                    repositoryManager.PersistenceDirectoryPath = repositoryManager.GetRepositoryItemPath(repository, repositoryItem);
                    var relativeDirectoryPath = repositoryManager.GetRelativePath(repository, repositoryItem);
                    var relativeDirectoryUrlPath = string.IsNullOrWhiteSpace(relativeDirectoryPath) ? "" : relativeDirectoryPath;
                    relativeDirectoryUrlPath = relativeDirectoryUrlPath.Length <= 1 ? "" : relativeDirectoryUrlPath.SubstringSafe(relativeDirectoryUrlPath.Length - 1) == "/" ? relativeDirectoryUrlPath : relativeDirectoryUrlPath + "/";

                    var storageProvider = storageProviderFactory.Create(repository, repositoryItem);
                    if (storageProvider == null)
                    {
                        var errorText = $"ApplicationID: {repository.ApplicationID}, RepositoryID: {repository.RepositoryID}, StorageType: {repository.StorageType} 확인 필요";
                        logger.Warning("[{LogCategory}] " + errorText, "StorageController/RemoveItem");

                        jsonContentResult.Message = errorText;
                        return Content(JsonConvert.SerializeObject(jsonContentResult), "application/json");
                    }

                    string deleteFileName;
                    if (repository.IsFileNameEncrypt == true)
                    {
                        deleteFileName = repositoryItem.ItemID;
                    }
                    else
                    {
                        deleteFileName = repositoryItem.FileName;
                    }

                    switch (StorageTypes.Normalize(repository.StorageType))
                    {
                        case "AzureBlob":
                        case "AwsS3":
                        case "GoogleCloudStorage":
                            var blobID = relativeDirectoryUrlPath + deleteFileName;
                            await storageProvider.DeleteAsync(blobID);
                            break;
                        case "FileSystem":
                            repositoryManager.Delete(deleteFileName);
                            break;
                        default:
                            var errorText = $"ApplicationID: {repository.ApplicationID}, RepositoryID: {repository.RepositoryID}, StorageType: {repository.StorageType} 확인 필요";
                            logger.Warning("[{LogCategory}] " + errorText, "StorageController/RemoveItem");
                            return BadRequest(errorText);
                    }

                    if (repository.IsLocalDbFileManaged == true)
                    {
                        ModuleExtensions.ExecuteMetaSQL(ReturnType.NonQuery, repository, "STR.SLT010.DD01", new
                        {
                            ApplicationID = applicationID,
                            repositoryItem.BusinessID,
                            RepositoryID = repositoryID,
                            repositoryItem.ItemID
                        });
                    }
                    else
                    {
                        await moduleApiClient.DeleteRepositoryItem(applicationID, repositoryID, repositoryItem.ItemID, repositoryItem.BusinessID);
                    }

                    jsonContentResult.Result = true;
                }
                else
                {
                    jsonContentResult.Message = $"ItemID: '{itemID}' 파일 요청 정보 확인 필요";
                }
            }
            catch (Exception exception)
            {
                jsonContentResult.Message = exception.Message;
                logger.Error("[{LogCategory}] " + exception.ToMessage(), "StorageController/RemoveItem");
            }

            return Content(JsonConvert.SerializeObject(jsonContentResult), "application/json");
        }

        [HttpGet("[action]")]
        public async Task<ActionResult> RemoveItems(string applicationID, string repositoryID, string dependencyID, string businessID)
        {
            var jsonContentResult = new JsonContentResult
            {
                Result = false
            };

            if (string.IsNullOrWhiteSpace(repositoryID) || string.IsNullOrWhiteSpace(dependencyID))
            {
                jsonContentResult.Message = "RepositoryID 또는 DependencyID 필수 요청 정보 필요";
                return Content(JsonConvert.SerializeObject(jsonContentResult), "application/json");
            }

            var repository = moduleApiClient.GetRepository(applicationID, repositoryID);

            if (repository == null)
            {
                jsonContentResult.Message = "RepositoryID 정보 확인 필요";
                return Content(JsonConvert.SerializeObject(jsonContentResult), "application/json");
            }

            try
            {
                List<RepositoryItems>? repositoryItems = null;
                if (repository.IsLocalDbFileManaged == true)
                {
                    repositoryItems = ModuleExtensions.ExecuteMetaSQL<RepositoryItems>(repository, "STR.SLT010.LD01", new
                    {
                        ApplicationID = applicationID,
                        BusinessID = businessID,
                        RepositoryID = repositoryID,
                        DependencyID = dependencyID
                    });
                }
                else
                {
                    repositoryItems = await moduleApiClient.GetRepositoryItems(applicationID, repositoryID, dependencyID, businessID);
                }

                if (repositoryItems != null && repositoryItems.Count > 0)
                {
                    var repositoryManager = new RepositoryManager();

                    foreach (var repositoryItem in repositoryItems)
                    {
                        repositoryManager.PersistenceDirectoryPath = repositoryManager.GetRepositoryItemPath(repository, repositoryItem);
                        var relativeDirectoryPath = repositoryManager.GetRelativePath(repository, repositoryItem);
                        var relativeDirectoryUrlPath = string.IsNullOrWhiteSpace(relativeDirectoryPath) ? "" : relativeDirectoryPath;
                        relativeDirectoryUrlPath = relativeDirectoryUrlPath.Length <= 1 ? "" : relativeDirectoryUrlPath.SubstringSafe(relativeDirectoryUrlPath.Length - 1) == "/" ? relativeDirectoryUrlPath : relativeDirectoryUrlPath + "/";


                        var storageProvider = storageProviderFactory.Create(repository, repositoryItem);
                        if (storageProvider == null)
                        {
                            var errorText = $"ApplicationID: {repository.ApplicationID}, RepositoryID: {repository.RepositoryID}, StorageType: {repository.StorageType} 확인 필요";
                            logger.Warning("[{LogCategory}] " + errorText, "StorageController/RemoveItems");

                            jsonContentResult.Message = errorText;
                            return Content(JsonConvert.SerializeObject(jsonContentResult), "application/json");
                        }

                        string deleteFileName;
                        if (repository.IsFileNameEncrypt == true)
                        {
                            deleteFileName = repositoryItem.ItemID;
                        }
                        else
                        {
                            deleteFileName = repositoryItem.FileName;
                        }

                        switch (StorageTypes.Normalize(repository.StorageType))
                        {
                            case "AzureBlob":
                            case "AwsS3":
                            case "GoogleCloudStorage":
                                var blobID = relativeDirectoryUrlPath + deleteFileName;
                                await storageProvider.DeleteAsync(blobID);
                                break;
                            case "FileSystem":
                                repositoryManager.Delete(deleteFileName);
                                break;
                            default:
                                var errorText = $"ApplicationID: {repository.ApplicationID}, RepositoryID: {repository.RepositoryID}, StorageType: {repository.StorageType} 확인 필요";
                                logger.Warning("[{LogCategory}] " + errorText, "StorageController/RemoveItems");
                                return BadRequest(errorText);
                        }

                        if (repository.IsLocalDbFileManaged == true)
                        {
                            ModuleExtensions.ExecuteMetaSQL(ReturnType.NonQuery, repository, "STR.SLT010.DD01", new
                            {
                                ApplicationID = applicationID,
                                repositoryItem.BusinessID,
                                RepositoryID = repositoryID,
                                repositoryItem.ItemID
                            });
                        }
                        else
                        {
                            await moduleApiClient.DeleteRepositoryItem(applicationID, repositoryID, repositoryItem.ItemID, repositoryItem.BusinessID);
                        }
                    }

                    jsonContentResult.Result = true;
                }
                else
                {
                    jsonContentResult.Message = $"DependencyID: '{dependencyID}' 파일 요청 정보 확인 필요";
                }
            }
            catch (Exception exception)
            {
                jsonContentResult.Message = exception.Message;
                logger.Error("[{LogCategory}] " + exception.ToMessage(), "StorageController/RemoveItems");
            }

            return Content(JsonConvert.SerializeObject(jsonContentResult), "application/json");
        }

        private async Task<ActionResult> VirtualFileDownload(DownloadResult downloadResult, string applicationID, string repositoryID, string fileName, string? subDirectory)
        {
            ActionResult result;

            if (string.IsNullOrWhiteSpace(repositoryID) || string.IsNullOrWhiteSpace(fileName))
            {
                downloadResult.Message = "RepositoryID 또는 fileName 필수 요청 정보 필요";
                result = StatusCode(StatusCodes.Status400BadRequest, downloadResult.Message);
                return result;
            }

            var repository = moduleApiClient.GetRepository(applicationID, repositoryID);

            if (repository == null)
            {
                downloadResult.Message = "RepositoryID 정보 확인 필요";
                result = StatusCode(StatusCodes.Status400BadRequest, downloadResult.Message);
                return result;
            }

            if (repository.IsVirtualPath == false)
            {
                downloadResult.Message = "Virtual 다운로드 지원 안함";
                result = StatusCode(StatusCodes.Status400BadRequest, downloadResult.Message);
                return result;
            }

            var repositoryManager = new RepositoryManager();

            if (repository.StorageType == "AzureBlob")
            {
                var container = new BlobContainerClient(repository.BlobConnectionString, repository.BlobContainerID.ToLower());
                await container.CreateIfNotExistsAsync(PublicAccessType.Blob);
                var blobID = (!string.IsNullOrWhiteSpace(applicationID) ? applicationID + "/" : "") + (!string.IsNullOrWhiteSpace(subDirectory) ? subDirectory + "/" : "") + fileName;
                var blob = container.GetBlobClient(blobID);
                if (await blob.ExistsAsync() == true)
                {
                    BlobDownloadInfo blobDownloadInfo = await blob.DownloadAsync();
                    result = File(blobDownloadInfo.Content, blobDownloadInfo.ContentType, fileName, true);

                    BlobProperties properties = await blob.GetPropertiesAsync();
                    downloadResult.FileName = fileName;
                    downloadResult.MimeType = properties.ContentType;
                    downloadResult.MD5 = properties.ContentHash.ToBase64String();
                    downloadResult.Length = properties.ContentLength;
                    downloadResult.CreationTime = properties.CreatedOn.LocalDateTime;
                    downloadResult.LastWriteTime = properties.LastModified.LocalDateTime;
                    downloadResult.Result = true;
                }
                else
                {
                    result = NotFound();
                    downloadResult.Message = $"파일을 찾을 수 없습니다. FileID - '{blobID}'";
                }
            }
            else
            {
                var persistenceDirectoryPath = repository.PhysicalPath;
                if (!string.IsNullOrWhiteSpace(applicationID))
                {
                    persistenceDirectoryPath = PathExtensions.Combine(repository.PhysicalPath, applicationID);
                }

                if (string.IsNullOrWhiteSpace(subDirectory))
                {
                    repositoryManager.PersistenceDirectoryPath = persistenceDirectoryPath;
                }
                else
                {
                    repositoryManager.PersistenceDirectoryPath = PathExtensions.Combine(persistenceDirectoryPath, subDirectory);
                }

                if (StoragePathGuard.TryResolveChildPath(repositoryManager.PersistenceDirectoryPath, fileName, out var filePath) == false)
                {
                    downloadResult.Message = "VirtualDownloadFile 파일 경로 확인 필요";
                    return BadRequest(downloadResult.Message);
                }
                try
                {
                    if (System.IO.File.Exists(filePath) == true)
                    {
                        var mimeType = GetMimeType(fileName);

                        result = PhysicalFile(filePath, mimeType, fileName, true);

                        var fileInfo = new FileInfo(filePath);
                        downloadResult.FileName = fileName;
                        downloadResult.MimeType = mimeType;
                        downloadResult.MD5 = GetFileMD5Hash(filePath);
                        downloadResult.Length = fileInfo.Length;
                        downloadResult.CreationTime = fileInfo.CreationTime;
                        downloadResult.LastWriteTime = fileInfo.LastWriteTime;
                        downloadResult.Result = true;
                    }
                    else
                    {
                        result = NotFound();
                        downloadResult.Message = $"파일을 찾을 수 없습니다. fileName - '{fileName}', subDirectory - '{subDirectory}'";
                    }
                }
                catch (Exception exception)
                {
                    result = StatusCode(StatusCodes.Status500InternalServerError, exception.ToMessage());
                    downloadResult.Message = $"파일을 다운로드 중 오류가 발생했습니다. fileName - '{fileName}', subDirectory - '{subDirectory}', message - '{exception.Message}'";
                    logger.Error("[{LogCategory}] " + $"{downloadResult.Message} - {exception.ToMessage()}", "StorageController/VirtualFileDownload");
                }
            }

            return result;
        }

        private async Task<ActionResult> ExecuteObjectFileDownload(DownloadResult downloadResult, string applicationID, string repositoryID, string itemID, string businessID, string? inlineYN = "")
        {
            _ = NotFound();
            ActionResult result;
            if (string.IsNullOrWhiteSpace(applicationID) || string.IsNullOrWhiteSpace(repositoryID) || string.IsNullOrWhiteSpace(itemID))
            {
                downloadResult.Message = "RepositoryID 또는 itemID 필수 요청 정보 필요";
                result = StatusCode(StatusCodes.Status400BadRequest, downloadResult.Message);
                return result;
            }

            var repository = moduleApiClient.GetRepository(applicationID, repositoryID);
            if (repository == null)
            {
                downloadResult.Message = "RepositoryID 정보 확인 필요";
                result = StatusCode(StatusCodes.Status400BadRequest, downloadResult.Message);
                return result;
            }

            RepositoryItems? repositoryItem = null;
            if (repository.IsLocalDbFileManaged == true)
            {
                var items = ModuleExtensions.ExecuteMetaSQL<RepositoryItems>(repository, "STR.SLT010.GD01", new
                {
                    ApplicationID = applicationID,
                    BusinessID = businessID,
                    RepositoryID = repositoryID,
                    ItemID = itemID
                });

                if (items != null && items.Count > 0)
                {
                    repositoryItem = items[0];
                }
            }
            else
            {
                repositoryItem = await moduleApiClient.GetRepositoryItem(applicationID, repositoryID, itemID, businessID);
            }

            if (repositoryItem == null)
            {
                downloadResult.Message = "파일 정보 없음";
                result = StatusCode(StatusCodes.Status400BadRequest, downloadResult.Message);
                return result;
            }

            var repositoryManager = new RepositoryManager();
            var relativeDirectoryPath = repositoryManager.GetRelativePath(repository, repositoryItem);
            var relativeDirectoryUrlPath = string.IsNullOrWhiteSpace(relativeDirectoryPath) ? "" : relativeDirectoryPath;
            relativeDirectoryUrlPath = relativeDirectoryUrlPath.Length <= 1 ? "" : relativeDirectoryUrlPath.SubstringSafe(relativeDirectoryUrlPath.Length - 1) == "/" ? relativeDirectoryUrlPath : relativeDirectoryUrlPath + "/";

            var storageProvider = storageProviderFactory.Create(repository, repositoryItem);
            if (storageProvider == null)
            {
                downloadResult.Message = $"ApplicationID: {repository.ApplicationID}, RepositoryID: {repository.RepositoryID}, StorageType: {repository.StorageType} 확인 필요";
                result = StatusCode(StatusCodes.Status400BadRequest, downloadResult.Message);
                return result;
            }

            string fileName;
            if (repository.IsFileNameEncrypt == true)
            {
                fileName = repositoryItem.ItemID;
            }
            else
            {
                fileName = repositoryItem.FileName;
            }

            var blobID = relativeDirectoryUrlPath + fileName;
            if (await storageProvider.FileExistsAsync(blobID) == true)
            {
                var downloadResultData = await storageProvider.DownloadAsync(blobID);
                if (downloadResultData == null)
                {
                    downloadResult.Message = $"파일을 찾을 수 없습니다. FileID - '{itemID}'";
                    return NotFound();
                }

                string downloadFileName;
                if (string.IsNullOrWhiteSpace(Path.GetExtension(repositoryItem.FileName)) == true && !string.IsNullOrWhiteSpace(repositoryItem.Extension))
                {
                    downloadFileName = string.Concat(repositoryItem.FileName, repositoryItem.Extension);
                }
                else
                {
                    downloadFileName = repositoryItem.FileName;
                }

                if (inlineYN.ToBoolean() == true)
                {
                    result = File(downloadResultData.Content, repositoryItem.MimeType, true);
                }
                else
                {
                    result = File(downloadResultData.Content, repositoryItem.MimeType, downloadFileName, true);
                }

                downloadResult.FileName = downloadFileName;
                downloadResult.MimeType = repositoryItem.MimeType;
                downloadResult.MD5 = repositoryItem.MD5;
                downloadResult.Length = repositoryItem.Size;
                downloadResult.CreationTime = repositoryItem.CreationTime;
                downloadResult.LastWriteTime = repositoryItem.LastWriteTime;
                downloadResult.Result = true;
            }
            else
            {
                result = NotFound();
                downloadResult.Message = $"파일을 찾을 수 없습니다. FileID - '{itemID}'";
            }

            return result;
        }

        private async Task<ActionResult> ExecuteFileDownload(DownloadResult downloadResult, string applicationID, string repositoryID, string itemID, string businessID, string? inlineYN = "")
        {
            ActionResult result = NotFound();

            if (string.IsNullOrWhiteSpace(applicationID) || string.IsNullOrWhiteSpace(repositoryID) || string.IsNullOrWhiteSpace(itemID))
            {
                downloadResult.Message = "RepositoryID 또는 itemID 필수 요청 정보 필요";
                result = StatusCode(StatusCodes.Status400BadRequest, downloadResult.Message);
                return result;
            }

            var repository = moduleApiClient.GetRepository(applicationID, repositoryID);
            if (repository == null)
            {
                downloadResult.Message = "RepositoryID 정보 확인 필요";
                result = StatusCode(StatusCodes.Status400BadRequest, downloadResult.Message);
                return result;
            }

            RepositoryItems? repositoryItem = null;
            if (repository.IsLocalDbFileManaged == true)
            {
                var items = ModuleExtensions.ExecuteMetaSQL<RepositoryItems>(repository, "STR.SLT010.GD01", new
                {
                    ApplicationID = applicationID,
                    BusinessID = businessID,
                    RepositoryID = repositoryID,
                    ItemID = itemID
                });

                if (items != null && items.Count > 0)
                {
                    repositoryItem = items[0];
                }
            }
            else
            {
                repositoryItem = await moduleApiClient.GetRepositoryItem(applicationID, repositoryID, itemID, businessID);
            }

            if (repositoryItem == null)
            {
                downloadResult.Message = "파일 정보 없음";
                return result;
            }

            try
            {
                var filePath = repositoryItem.PhysicalPath;
                var persistenceDirectoryPath = repository.PhysicalPath;
                if (IsSafeRelativePath(repositoryItem.CustomPath1) == false || IsSafeRelativePath(repositoryItem.CustomPath2) == false || IsSafeRelativePath(repositoryItem.CustomPath3) == false)
                {
                    downloadResult.Message = "ExecuteFileDownload CustomPath 요청 정보 확인 필요";
                    return BadRequest(downloadResult.Message);
                }

                var customStoragePath = new RepositoryManager().GetCustomFileStoragePath(repositoryItem.CustomPath1, repositoryItem.CustomPath2, repositoryItem.CustomPath3);
                if (string.IsNullOrWhiteSpace(customStoragePath) == false)
                {
                    if (StoragePathGuard.TryResolveChildPath(repository.PhysicalPath, customStoragePath, out var customDirectoryPath) == false)
                    {
                        downloadResult.Message = "파일 경로 확인 필요";
                        return BadRequest(downloadResult.Message);
                    }

                    persistenceDirectoryPath = customDirectoryPath;
                }

                if (StoragePathGuard.TryResolveChildPath(persistenceDirectoryPath, Path.GetRelativePath(persistenceDirectoryPath, filePath), out var safeFilePath) == false)
                {
                    downloadResult.Message = "파일 경로 확인 필요";
                    return BadRequest(downloadResult.Message);
                }

                filePath = safeFilePath;
                if (System.IO.File.Exists(filePath) == true)
                {
                    var mimeType = repositoryItem.MimeType;
                    if (string.IsNullOrWhiteSpace(mimeType))
                    {
                        mimeType = GetMimeType(repositoryItem.FileName);
                    }

                    string downloadFileName;
                    if (string.IsNullOrWhiteSpace(Path.GetExtension(repositoryItem.FileName)) == true && !string.IsNullOrWhiteSpace(repositoryItem.Extension))
                    {
                        downloadFileName = string.Concat(repositoryItem.FileName, repositoryItem.Extension);
                    }
                    else
                    {
                        downloadFileName = repositoryItem.FileName;
                    }

                    if (inlineYN.ToBoolean() == true)
                    {
                        result = PhysicalFile(filePath, mimeType, true);
                    }
                    else
                    {
                        result = PhysicalFile(filePath, mimeType, downloadFileName, true);
                    }

                    var fileInfo = new FileInfo(filePath);
                    downloadResult.FileName = downloadFileName;
                    downloadResult.MimeType = mimeType;
                    downloadResult.MD5 = repositoryItem.MD5;
                    downloadResult.Length = fileInfo.Length;
                    downloadResult.CreationTime = fileInfo.CreationTime;
                    downloadResult.LastWriteTime = fileInfo.LastWriteTime;
                    downloadResult.Result = true;
                }
                else
                {
                    result = NotFound();
                    downloadResult.Message = $"파일을 찾을 수 없습니다. FileID - '{itemID}'";
                }
            }
            catch (Exception exception)
            {
                result = StatusCode(StatusCodes.Status500InternalServerError, exception.ToMessage());
                downloadResult.Message = $"파일을 다운로드 중 오류가 발생했습니다. FileID - '{itemID}', '{exception.Message}'";
                logger.Error("[{LogCategory}] " + $"{downloadResult.Message} - {exception.ToMessage()}", "StorageController/ExecuteFileDownload");
            }

            return result;
        }

        [HttpGet("[action]")]
        public string GetMimeType(string path)
        {
            var result = MimeHelper.GetMimeType(Path.GetFileName(path));
            if (string.IsNullOrWhiteSpace(result))
            {
                result = "application/octet-stream";
            }

            return result;
        }

        private static string GetFileMD5Hash(string filePath)
        {
            using var md5 = MD5.Create();
            using var stream = System.IO.File.OpenRead(filePath);
            return Convert.ToHexString(md5.ComputeHash(stream));
        }

        private static string GetStreamMD5Hash(Stream fileStream)
        {
            fileStream.Position = 0;
            using var md5 = MD5.Create();
            var hash = Convert.ToHexString(md5.ComputeHash(fileStream));
            fileStream.Position = 0;
            return hash;
        }

        [HttpGet("[action]")]
        public string GetMD5Hash(string value)
        {
            return Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(value)));
        }

        private static Dictionary<string, int> ParseUploadOptions(string options)
        {
            var optionsDict = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(options))
            {
                return optionsDict;
            }

            var pairs = options.Split(',', StringSplitOptions.RemoveEmptyEntries);
            foreach (var pair in pairs)
            {
                var keyValue = pair.Split('=', StringSplitOptions.RemoveEmptyEntries);
                if (keyValue.Length == 2 && int.TryParse(keyValue[1], out int value))
                {
                    optionsDict[keyValue[0].Trim()] = value;
                }
            }
            return optionsDict;
        }

        private async Task<long> CopyRequestBodyAsync(Stream destination, long maxLength)
        {
            var buffer = ArrayPool<byte>.Shared.Rent(81920);
            try
            {
                long totalLength = 0;
                int readLength;
                while ((readLength = await Request.Body.ReadAsync(buffer.AsMemory(), HttpContext.RequestAborted)) > 0)
                {
                    totalLength += readLength;
                    if (totalLength > maxLength)
                    {
                        return -1;
                    }

                    await destination.WriteAsync(buffer.AsMemory(0, readLength), HttpContext.RequestAborted);
                }

                return totalLength;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        private static string ToRelativeUrlPath(string? relativeDirectoryPath)
        {
            var result = string.IsNullOrWhiteSpace(relativeDirectoryPath) ? "" : relativeDirectoryPath;
            return result.Length <= 1 ? "" : result.SubstringSafe(result.Length - 1) == "/" ? result : result + "/";
        }

        private static bool IsImagePixelLimitExceeded(MemoryStream imageStream)
        {
            var maxImagePixels = ModuleConfiguration.MaxImagePixels;
            if (maxImagePixels <= 0 || imageStream.Length == 0)
            {
                return false;
            }

            using var headerStream = new MemoryStream(imageStream.GetBuffer(), 0, (int)imageStream.Length, false);
            using var codec = SKCodec.Create(headerStream);
            return codec != null && (long)codec.Info.Width * codec.Info.Height > maxImagePixels;
        }

        private MemoryStream? ResizeImage(MemoryStream inputStream, int maxWidth, int maxHeight)
        {
            try
            {
                using var decodeStream = new MemoryStream(inputStream.GetBuffer(), 0, (int)inputStream.Length, false);
                using var originalBitmap = SKBitmap.Decode(decodeStream);
                if (originalBitmap == null)
                {
                    return null;
                }

                if (originalBitmap.Width <= maxWidth && originalBitmap.Height <= maxHeight)
                {
                    return new MemoryStream(inputStream.ToArray());
                }

                var ratioX = (double)maxWidth / originalBitmap.Width;
                var ratioY = (double)maxHeight / originalBitmap.Height;
                var ratio = Math.Min(ratioX, ratioY);

                var newWidth = (int)(originalBitmap.Width * ratio);
                var newHeight = (int)(originalBitmap.Height * ratio);

                var resizedInfo = new SKImageInfo(newWidth, newHeight);
                using var resizedBitmap = originalBitmap.Resize(resizedInfo, new SKSamplingOptions());

                if (resizedBitmap == null) return null;

                using var image = SKImage.FromBitmap(resizedBitmap);
                using var resizedStream = new MemoryStream();
                var codec = SKCodec.Create(resizedStream);
                var format = codec?.EncodedFormat ?? SKEncodedImageFormat.Jpeg;
                var outputStream = new MemoryStream();
                image.Encode(format, 90).SaveTo(outputStream);
                outputStream.Position = 0;
                return outputStream;
            }
            catch (Exception ex)
            {
                logger.Error("[{LogCategory}] Error resizing image: " + ex.Message, "StorageController/ResizeImage");
                return null;
            }
        }

        private static RepositoryItems DeepClone(RepositoryItems source)
        {
            return new RepositoryItems
            {
                ApplicationID = source.ApplicationID,
                BusinessID = source.BusinessID,
                RepositoryID = source.RepositoryID,
                ItemID = source.ItemID,
                DependencyID = source.DependencyID,
                FileName = source.FileName,
                SortingNo = source.SortingNo,
                Comment = source.Comment,
                PhysicalPath = source.PhysicalPath,
                AbsolutePath = source.AbsolutePath,
                RelativePath = source.RelativePath,
                Extension = source.Extension,
                Size = source.Size,
                MD5 = source.MD5,
                MimeType = source.MimeType,
                CreationTime = source.CreationTime,
                LastWriteTime = source.LastWriteTime,
                CustomPath1 = source.CustomPath1,
                CustomPath2 = source.CustomPath2,
                CustomPath3 = source.CustomPath3,
                PolicyPath = source.PolicyPath,
                CreatedMemberNo = source.CreatedMemberNo,
                CreatedAt = source.CreatedAt,
                ModifiedAt = source.ModifiedAt
            };
        }

        private static bool TryNormalizeDisposition(string? disposition, out string safeDisposition)
        {
            safeDisposition = "";
            if (string.IsNullOrWhiteSpace(disposition) == true)
            {
                return true;
            }

            var value = disposition.Trim();
            if (value.AsSpan().IndexOfAny(s_myChars) > -1)
            {
                return false;
            }

            if (value.Equals("inline", StringComparison.OrdinalIgnoreCase) == true)
            {
                safeDisposition = "inline";
                return true;
            }

            if (value.Equals("attachment", StringComparison.OrdinalIgnoreCase) == true)
            {
                safeDisposition = "attachment";
                return true;
            }

            return false;
        }

        private static readonly char[] RelativePathSeparators = new[] { '/', '\\' };

        private static bool HasUnsafeFileName(params string?[] fileNames)
        {
            return fileNames.Any(p => string.IsNullOrEmpty(p) == false && StoragePathGuard.IsSafeFileName(p) == false);
        }

        private static bool HasDisallowedExtension(string? uploadExtensions, params string?[] fileNames)
        {
            var allowExtensions = uploadExtensions.ToStringSafe().Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (allowExtensions.Length == 0 || allowExtensions.Any(p => p == "*" || p == "*/*") == true)
            {
                return false;
            }

            return fileNames.Select(p => Path.GetExtension(p)?.TrimStart('.'))
                .Any(extension => string.IsNullOrEmpty(extension) == false
                    && allowExtensions.Any(p => string.Equals(p.TrimStart('*', '.'), extension, StringComparison.OrdinalIgnoreCase)) == false);
        }

        private static string ToScriptString(string value)
        {
            return JsonConvert.SerializeObject(value, new JsonSerializerSettings { StringEscapeHandling = StringEscapeHandling.EscapeHtml });
        }

        private static bool IsSafeRelativePath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) == true)
            {
                return true;
            }

            return Path.IsPathRooted(path) == false
                && path.Split(RelativePathSeparators, StringSplitOptions.RemoveEmptyEntries)
                    .Any(segment => segment == "..") == false
                && path.AsSpan().IndexOfAny(s_myChars) == -1;
        }
    }
}


