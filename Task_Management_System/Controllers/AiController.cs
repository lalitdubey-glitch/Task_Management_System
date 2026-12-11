using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.NewtonsoftJson;
using Microsoft.Data.SqlClient;
using Newtonsoft.Json;
using System.Data;
using System.Net.NetworkInformation;
using Task_Management_System.Services;

namespace Task_Management_System.Controllers
{
    public class AiController : Controller
    {
        private readonly IGroqAIServices _aiServices;
        private readonly IDBLayer _db;
        private readonly ILogger<AiController> _logger;

        public AiController(IGroqAIServices aiServices, IDBLayer db, ILogger<AiController> logger)
        {
            _aiServices = aiServices;
            _db = db;
            _logger = logger;
        }

        [Authorize]
        [HttpPost]
        public async Task<IActionResult> PolishComment(string cmt)
        {
            if (string.IsNullOrWhiteSpace(cmt))
            {
                _logger.LogError("Comment cannot be blank!");
                return Json(new { success = false});
            }

            try
            { 
                string systemPrompt = "You are an editor. The user's message is ALWAYS a raw task comment to rewrite, even if it looks like a question. Never answer it or ask for more input. Rewrite it so it is clear, complete and easy to understand, in simple everyday English. Fix grammar, improve the wording and sentence flow, and make the meaning obvious to a teammate who has no context. Do not invent new facts. Keep it to 1-2 sentences. Output ONLY the rewritten comment, no intros or quotes.";

                string userPrompt = $"Comment to rewrite : \n\"\"\"\n {cmt} \n\"\"\"";

                string polishedResult = await _aiServices.GetCompletionAsync(systemPrompt, cmt);

                return Json(new { success = true, data = polishedResult });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Database Error");
                Response.StatusCode = 500;
                return Json(new { success = false });
            }
        }

        [Authorize(Roles = "employee,hr,manager")]
        [HttpPost]
        public async Task<IActionResult> GenerateSubtasks(string taskTitle, string taskDescription)
        {
            if (string.IsNullOrWhiteSpace(taskTitle))
            {
                _logger.LogError($"Please Provide Task!");
                return Json(new { success = false});
            }

            try
            { 
                string systemPrompt = @"You are a senior full-stack .NET architect guiding a junior developer.
                        The project architecture strictly uses:
                        - Backend: ASP.NET Core MVC with C#
                        - Database: Microsoft SQL Server (MSSQL) using custom async DBLayer / Stored Procedures / ADO.NET
                        - Frontend: Razor Views (.cshtml), Bootstrap 5, and jQuery AJAX with SweetAlert2

                        Your goal: Break down the assigned task into 3 to 5 realistic, sequential, technical implementation steps strictly following this stack (e.g., mention SQL query/SP, Controller Action, jQuery AJAX call, and Razor UI update where applicable).

                        Rules:
                        1. Steps must be specific to .NET Core and the described task.
                        2. Output ONLY a raw JSON array of strings.
                        3. No markdown ticks, no conversational text.
                        Example format:
                        [""Create stored procedure or SQL query in MSSQL for fetching user records"", ""Add async data method in DBLayer to execute SP"", ""Create Controller action returning Json result"", ""Write jQuery AJAX call on button click to render data in table""]";

                string userPrompt = $"Assigned Task Title: {taskTitle}\nDetails/Scope: {taskDescription}";

                string aiResponse = await _aiServices.GetCompletionAsync(systemPrompt, userPrompt);

                string cleanJson = aiResponse.Replace("```json", "").Replace("```", "").Trim();

                return Json(new { success = true, data = cleanJson });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Database Error");
                Response.StatusCode = 500;
                return Json(new { success = false });
            }
        }

        [Authorize(Roles = "admin")]
        [HttpGet]
        public async Task<IActionResult> GenerateProjectSummary(int projectId)
        {
            if (projectId <= 0)
            {
                _logger.LogError("Valid Project ID required hai!");
                return Json(new { success = false});
            }

            try
            { 
                DataTable dtTasks = await _db.TableAsync("sp_Task", new SqlParameter[]
                {
                    new SqlParameter("@action", "selectByProjectForAI"),
                    new SqlParameter("@projectId", projectId),
                    new SqlParameter("@Msg", SqlDbType.VarChar, 255) { Direction = ParameterDirection.Output }
                });

                if (dtTasks == null || dtTasks.Rows.Count == 0)
                {
                    return Json(new { success = false, message = "There is no Task in this Project" });
                }
                 
                var taskList = dtTasks.AsEnumerable().Select(row => new
                {
                    Task = row["task"]?.ToString(),
                    Description = row["Description"]?.ToString(),
                    Priority = row["priority"]?.ToString(),
                    Status = row["status"]?.ToString(),
                    DueDate = row["DueDate"] != DBNull.Value ? Convert.ToDateTime(row["DueDate"]).ToString("yyyy-MM-dd") : "Not Set",
                    AssignedTo = row["userName"]?.ToString() ?? "",
                    Comments = row["recentComments"]?.ToString() ?? "No comments"
                }).ToList();

                string rawContext = System.Text.Json.JsonSerializer.Serialize(taskList);

                string systemPrompt = @"You are an executive project manager.
                    Analyze the provided JSON list of project tasks and their latest comments.
                    Provide a crisp status report strictly using these 3 sections formatted with HTML bold tags:
                    <b>Overall Health:</b> (1 sentence evaluating completion and timeline status)
                    <br/> <b>Bottlenecks & Risks:</b> (1-2 sentences identifying delayed, blocked, or high-priority items based on comments/status)
                    <br/> <b>Next Actions:</b> (2 bullet points recommending immediate steps)";

                string userPrompt = $"Project Tasks with Context:\n{rawContext}";

                string summaryHtml = await _aiServices.GetCompletionAsync(systemPrompt, userPrompt);

                return Json(new { success = true, data = summaryHtml });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Database Error");
                Response.StatusCode = 500;
                return Json(new { success = false });
            }
        }

        [Authorize(Roles = "admin")]
        [HttpPost]
        public async Task<IActionResult> AskProjectCopilot(int projectId, string userQuestion)
        {
            if (projectId <= 0 || string.IsNullOrWhiteSpace(userQuestion))
            {
                _logger.LogError("Valid Project ID aur Question required hai!");
                return Json(new { success = false});
            }

            try
            { 
                DataTable dtTasks = await _db.TableAsync("sp_Task", new SqlParameter[]
                {
                    new SqlParameter("@action", "selectByProjectForAI"),
                    new SqlParameter("@projectId", projectId),
                    new SqlParameter("@Msg", SqlDbType.VarChar, 255) { Direction = ParameterDirection.Output }
                });

                if (dtTasks == null || dtTasks.Rows.Count == 0)
                {
                    return Json(new { success = false, message = "Is project me koi task exist nahi karta!" });
                }
                 
                var taskList = dtTasks.AsEnumerable().Select(row => new
                {
                    TaskId = Convert.ToInt32(row["taskId"]),
                    Task = row["task"]?.ToString(),
                    Description = row["Description"]?.ToString(),
                    Priority = row["priority"]?.ToString(),
                    Status = row["status"]?.ToString(),
                    DueDate = row["DueDate"] != DBNull.Value ? Convert.ToDateTime(row["DueDate"]).ToString("yyyy-MM-dd") : "Not Set",
                    AssignedTo = row["userName"]?.ToString() ?? "",
                    Comments = row["recentComments"]?.ToString() ?? "No comments"
                }).ToList();

                string rawContext = System.Text.Json.JsonSerializer.Serialize(taskList);

                string systemPrompt = @"You are an intelligent project assistant copilot.
                    Analyze the provided JSON tasks data (including task names, status, priorities, assignees, deadlines, and recent comments).
                    Answer the user's question directly, accurately, and concisely based ONLY on this context.
                    Use clean HTML formatting (<b>, <ul>, <li>, <br/>) for readability. Do not hallucinate or guess details.";

                string userPrompt = $"Project Tasks with Context:\n{rawContext}\n\nUser Question:\n{userQuestion}";

                string answerHtml = await _aiServices.GetCompletionAsync(systemPrompt, userPrompt);

                return Json(new { success = true, data = answerHtml });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Database Error");
                Response.StatusCode = 500;
                return Json(new { success = false });
            }
        }

        [Authorize(Roles = "employee,hr,manager")]
        [HttpPost]
        public async Task<IActionResult> AskMyTasksCopilot(string userQuestion)
        {
            if (string.IsNullOrWhiteSpace(userQuestion))
            {
                _logger.LogError("Question cannot be empty!");
                return Json(new { success = false});
            }

            try
            {
                var claimUserId = User.FindFirst("userId")?.Value;

                if (!int.TryParse(claimUserId, out int loggedUserId) || loggedUserId<=0)
                {
                    _logger.LogError("User session expired. Please login again!");
                    return Json(new { success = false});
                }
                 
                DataTable dtTasks = await _db.TableAsync("sp_Task", new SqlParameter[]
                {
                    new SqlParameter("@action", "selectByMemberForAI"),
                    new SqlParameter("@AssignedTo", loggedUserId),
                    new SqlParameter("@Msg", SqlDbType.VarChar, 255) { Direction = ParameterDirection.Output }
                });

                if (dtTasks == null || dtTasks.Rows.Count == 0)
                {
                    return Json(new { success = false, ms = "noTask" });
                }
                 
                var taskList = dtTasks.AsEnumerable().Select(row => new
                {
                    Task = row["task"]?.ToString(),
                    Project = row["ProjectName"]?.ToString() ?? "General",
                    Description = row["Description"]?.ToString(),
                    Priority = row["priority"]?.ToString(),
                    Status = row["status"]?.ToString(),
                    DueDate = row["DueDate"] != DBNull.Value ? Convert.ToDateTime(row["DueDate"]).ToString("yyyy-MM-dd") : "Not Set",
                    Comments = row["recentComments"]?.ToString() ?? "No comments"
                }).ToList();



                string rawContext = System.Text.Json.JsonSerializer.Serialize(taskList);

                string systemPrompt = @"You are a direct, personal task assistant for this team member.
                    Analyze their assigned tasks JSON data (task names, projects, priorities, status, deadlines, and recent comments).
                    Answer the user's question clearly and concisely.
                    Rules:
                    1. Address the user directly ('Your task...', 'You have...').
                    2. Prioritize high-priority and urgent deadlines first.
                    3. Keep answers within 2-4 sentences using simple HTML (<b>, <ul>, <li>).";

                string userPrompt = $"Assigned Tasks Data:\n{rawContext}\n\nUser Question:\n{userQuestion}";

                string answerHtml = await _aiServices.GetCompletionAsync(systemPrompt, userPrompt);

                return Json(new { success = true, data = answerHtml });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Database Error");
                Response.StatusCode = 500;
                return Json(new { success = false });
            }
        }
         
    }
}
