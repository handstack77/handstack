using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using HandStack.Core.ExtensionMethod;
using HandStack.Core.Helpers;
using HandStack.Web;
using HandStack.Web.Extensions;
using HandStack.Web.MessageContract.DataObject;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;

using Newtonsoft.Json.Linq;

using prompter.Entity;
using prompter.KernelPlugin;

namespace HDS.Function.SKF
{
    public class SKF010
    {
        protected async Task<DataSet?> GF01(List<DynamicParameter> dynamicParameters, DataContext dataContext)
        {
            string typeMember = "SYS.SKF010.GF01";
            using (DataSet? result = new DataSet())
            {
                result.BuildExceptionData();

                string userWorkID = dynamicParameters.Value("UserWorkID").ToStringSafe();
                string applicationID = dynamicParameters.Value("ApplicationID").ToStringSafe();
                string prompt = dynamicParameters.Value("Prompt").ToStringSafe();

                if (string.IsNullOrEmpty(userWorkID) == true
                    || string.IsNullOrEmpty(applicationID) == true
                    || string.IsNullOrEmpty(prompt) == true
                )
                {
                    result.BuildExceptionData("Y", "Warning", "필수 요청 정보 확인 필요", typeMember);
                    goto TransactionException;
                }

                try
                {
                    var openAIModelId = dataContext.functionHeader.Configuration?.Get<string>("OpenAIModelId").ToStringSafe();
                    var openAIApiKey = dataContext.functionHeader.Configuration?.Get<string>("OpenAIApiKey").ToStringSafe();

                    if (string.IsNullOrEmpty(openAIModelId) == true || string.IsNullOrEmpty(openAIApiKey) == true)
                    {
                        result.BuildExceptionData("Y", "Warning", "OpenAI 자격 증명 확인 필요", typeMember);
                        goto TransactionException;
                    }

                    Kernel kernel = Kernel.CreateBuilder()
                        .AddOpenAIChatCompletion(openAIModelId, openAIApiKey)
                        .Build();

                    var promptResult = await kernel.InvokePromptAsync(prompt);

                    DataTableHelper dataTableBuilder = new DataTableHelper();
                    dataTableBuilder.AddColumn("PromptResult", typeof(string));

                    dataTableBuilder.NewRow();
                    dataTableBuilder.SetValue(0, 0, promptResult.ToString());

                    using (DataTable table = dataTableBuilder.GetDataTable())
                    {
                        result.Tables.Add(table);
                    }
                }
                catch (Exception exception)
                {
                    result.BuildExceptionData("Y", "Error", exception.Message, typeMember);
                    goto TransactionException;
                }

TransactionException:
                if (result.Tables.Count == 1)
                {
                    result.Tables.Add(new DataTable());
                }

                return result;
            }
        }

        protected async Task<DataSet?> GF02(List<DynamicParameter> dynamicParameters, DataContext dataContext)
        {
            string typeMember = "SYS.SKF010.GF02";
            using (DataSet? result = new DataSet())
            {
                result.BuildExceptionData();

                string userWorkID = dynamicParameters.Value("UserWorkID").ToStringSafe();
                string applicationID = dynamicParameters.Value("ApplicationID").ToStringSafe();
                string prompt = dynamicParameters.Value("Prompt").ToStringSafe();
                string language = dynamicParameters.Value("Language").ToStringSafe();

                if (string.IsNullOrEmpty(userWorkID) == true
                    || string.IsNullOrEmpty(applicationID) == true
                    || string.IsNullOrEmpty(prompt) == true
                    || string.IsNullOrEmpty(language) == true
                )
                {
                    result.BuildExceptionData("Y", "Warning", "필수 요청 정보 확인 필요", typeMember);
                    goto TransactionException;
                }

                try
                {
                    var openAIModelId = dataContext.functionHeader.Configuration?.Get<string>("OpenAIModelId").ToStringSafe();
                    var openAIApiKey = dataContext.functionHeader.Configuration?.Get<string>("OpenAIApiKey").ToStringSafe();

                    if (string.IsNullOrEmpty(openAIModelId) == true || string.IsNullOrEmpty(openAIApiKey) == true)
                    {
                        result.BuildExceptionData("Y", "Warning", "OpenAI 자격 증명 확인 필요", typeMember);
                        goto TransactionException;
                    }

                    Kernel kernel = Kernel.CreateBuilder()
                        .AddOpenAIChatCompletion(openAIModelId, openAIApiKey)
                        .Build();

                    kernel.ImportPluginFromType<MathPlugin>("math");
                    kernel.ImportPluginFromType<TimePlugin>("time");
                    kernel.ImportPluginFromType<TextPlugin>("text");

                    string promptsPath = PathExtensions.Combine(ModuleConfiguration.ModuleBasePath, "Prompts", "CodingPlugin");
                    var prompts = kernel.CreatePluginFromPromptDirectory(promptsPath);

                    ChatHistory history = new ChatHistory();
                    List<string> strings = new List<string>();
                    var fewShotText = dataContext.functionHeader.Configuration?.Get<string>("FewShots");
                    if (fewShotsText != null) {
                        var fewShots = JArray.Parse(fewShotsText);
                        foreach (JObject fewShot in fewShots)
                        {
                            foreach (var keyValue in fewShot)
                            {
                                strings.Add($"<message role=\"{keyValue.Key}\">{keyValue.Value}</message>");
                            }
                        }
                    }

                    var promptResult = await kernel.InvokeAsync(
                        prompts["Explain"],
                        new()
                        {
                            { "prompt", prompt },
                            { "language", language },
                            { "fewshot", string.Join("\n", strings) },
                            { "history", string.Join("\n", history.Select(x => $"{x.Role}: {x.Content}")) }
                        }
                    );

                    string message = promptResult.ToString();

                    history.AddUserMessage(prompt);
                    history.AddAssistantMessage(message);

                    DataTableHelper dataTableBuilder = new DataTableHelper();
                    dataTableBuilder.AddColumn("PromptResult", typeof(string));
                    dataTableBuilder.NewRow();
                    dataTableBuilder.SetValue(0, 0, promptResult.ToString());

                    using (DataTable table = dataTableBuilder.GetDataTable())
                    {
                        result.Tables.Add(table);
                    }
                }
                catch (Exception exception)
                {
                    result.BuildExceptionData("Y", "Error", exception.Message, typeMember);
                    goto TransactionException;
                }

TransactionException:
                if (result.Tables.Count == 1)
                {
                    result.Tables.Add(new DataTable());
                }

                return result;
            }
        }
    }
}
