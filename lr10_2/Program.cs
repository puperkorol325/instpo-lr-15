using System.Net;
using System.Text;
using System.Text.Json;
using System.IdentityModel.Tokens.Jwt;
using Microsoft.IdentityModel.Tokens;
using System.Security.Claims;

namespace lr10_2
{
    class Program
    {
        static private string JwtSecret;
        static private string JwtIssuer;
        static private string JwtAudience;
        static private int JwtExpirationMinutes;

        static void Main(string[] args)
        {
            var configPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
            var json = File.ReadAllText(configPath);
            var config = JsonSerializer.Deserialize<AppConfig>(json) ?? new AppConfig();

            var envPort = Environment.GetEnvironmentVariable("API_PORT");
            if (!string.IsNullOrEmpty(envPort) && int.TryParse(envPort, out var port))
            {
                config.ListenUrls = new[] { $"http://localhost:{port}/" };
            }
            var envSecret = Environment.GetEnvironmentVariable("JWT_SECRET");
            JwtSecret = config.JwtSecret;
            JwtIssuer = config.JwtIssuer;
            JwtAudience = config.JwtAudience;
            JwtExpirationMinutes = config.JwtExpirationMinutes;
            if (!string.IsNullOrEmpty(envSecret)) config.JwtSecret = envSecret;

            SimpleLogger.Initialize(config.LogFilePath, config.LogLevel);
            SimpleLogger.Info($"🚀 Сервер запускается. URL: {string.Join(", ", config.ListenUrls)}");
            SimpleLogger.Info($"📊 Уровень логирования: {config.LogLevel}");

            HttpListener httpListener = new HttpListener();
            foreach (var url in config.ListenUrls)
                httpListener.Prefixes.Add(url);

            try
            {
                httpListener.Start();
                Console.WriteLine("Сервер запущен. Ожидание запросов на http://localhost:5000/");
                Console.WriteLine("Доступные endpoints:");
                Console.WriteLine("  POST /api/auth/register - Регистрация");
                Console.WriteLine("  POST /api/auth/login    - Вход (получение JWT)");
                Console.WriteLine("  GET/POST/PUT/DELETE /api/tasks - Задачи (защищено)");

                while (true)
                {
                    HttpListenerContext context = httpListener.GetContext();
                    ThreadPool.QueueUserWorkItem((state) =>
                    {
                        try
                        {
                            ProcessRequest(context);
                        }
                        catch (Exception ex)
                        {
                            errors.Add(new Error("Request", "Ошибка обработки запроса"));
                            Console.WriteLine($"Ошибка: {ex.Message}");
                        }
                    });
                }
            }
            catch (Exception ex)
            {
                errors.Add(new Error("Server", "Ошибка сервера"));
                Console.WriteLine($"Ошибка сервера: {ex.Message}");
            }
            finally
            {
                httpListener.Stop();
            }
        }

        static void ProcessRequest(HttpListenerContext context)
        {
            HttpListenerRequest request = context.Request;
            HttpListenerResponse response = context.Response;

            Console.WriteLine($"[{request.HttpMethod}] {request.RawUrl}");

            try
            {
                string path = request.Url.AbsolutePath.Trim('/').ToLower();
                string[] segments = request.Url.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);

                if (segments.Length >= 2 && segments[0].ToLower() == "api" && segments[1].ToLower() == "auth")
                {
                    HandleAuthRequest(request, response, segments);
                    return;
                }

                if (segments.Length >= 2 && segments[0].ToLower() == "api" && segments[1].ToLower() == "tasks")
                {
                    if (request.HttpMethod is "POST" or "PUT" or "DELETE")
                    {
                        if (!ValidateJwtToken(request, out string errorMessage))
                        {
                            response.StatusCode = 401;
                            SendJsonResponse(response, new { error = "Unauthorized", message = errorMessage });
                            return;
                        }
                    }
                    HandleTasksRequest(request, response, segments);
                    return;
                }

                if (segments.Length >= 2 && segments[0].ToLower() == "api" && segments[1].ToLower() == "errors")
                {
                    HandleErrorsRequest(request, response, segments);
                    return;
                }

                response.StatusCode = 404;
                SendJsonResponse(response, new { error = "Endpoint not found" });
            }
            catch (Exception ex)
            {
                response.StatusCode = 500;
                SendJsonResponse(response, new { error = "Internal server error", details = ex.Message });
            }
            finally
            {
                response.Close();
            }
        }

        static void HandleAuthRequest(HttpListenerRequest request, HttpListenerResponse response, string[] segments)
        {
            string method = request.HttpMethod;
            string action = segments.Length >= 3 ? segments[2].ToLower() : "";

            if (method == "POST" && action == "register")
            {
                HandleRegister(request, response);
                return;
            }

            if (method == "POST" && action == "login")
            {
                HandleLogin(request, response);
                return;
            }

            response.StatusCode = 404;
            SendJsonResponse(response, new { error = "Auth endpoint not found" });
        }

        static void HandleRegister(HttpListenerRequest request, HttpListenerResponse response)
        {
            try
            {
                using var reader = new StreamReader(request.InputStream, request.ContentEncoding);
                string body = reader.ReadToEnd();
                var registerData = JsonSerializer.Deserialize<AuthRequest>(body);


                if (string.IsNullOrEmpty(registerData?.email) || string.IsNullOrEmpty(registerData?.password))
                {
                    response.StatusCode = 400;
                    SendJsonResponse(response, new { error = "Bad request", message = "Email и пароль обязательны" });
                    return;
                }

                if (_users.Any(u => u.Email.Equals(registerData.email, StringComparison.OrdinalIgnoreCase)))
                {
                    response.StatusCode = 400;
                    SendJsonResponse(response, new { error = "Conflict", message = "Пользователь с таким email уже существует" });
                    return;
                }

                int id = 0;

                if (_users.Count - 1 >= 0)
                {
                    id = _users[_users.Count - 1].Id + 1;
                }

                var newUser = new User
                {
                    Id = id,
                    Email = registerData.email,
                    PasswordHash = PasswordHelper.HashPassword(registerData.password),
                    Name = registerData.name
                };
                _users.Add(newUser);

                var token = GenerateJwtToken(newUser);

                response.StatusCode = 201;
                SendJsonResponse(response, new
                {
                    message = "Регистрация успешна",
                    token = token,
                    email = newUser.Email,
                    expiresAt = DateTime.UtcNow.AddMinutes(JwtExpirationMinutes)
                });
                Console.WriteLine($"[AUTH] Зарегистрирован пользователь: {newUser.Email}");
            }
            catch (Exception ex)
            {
                response.StatusCode = 400;
                SendJsonResponse(response, new { error = "Bad request", message = ex.Message });
            }
        }

        static void HandleLogin(HttpListenerRequest request, HttpListenerResponse response)
        {
            try
            {
                using var reader = new StreamReader(request.InputStream, request.ContentEncoding);
                string body = reader.ReadToEnd();
                var loginData = JsonSerializer.Deserialize<AuthRequest>(body);

                if (string.IsNullOrEmpty(loginData?.email) || string.IsNullOrEmpty(loginData?.password))
                {
                    response.StatusCode = 401;
                    SendJsonResponse(response, new { error = "Unauthorized", message = "Email и пароль обязательны" });
                    return;
                }

                // Поиск пользователя
                var user = _users.FirstOrDefault(u => u.Email.Equals(loginData.email, StringComparison.OrdinalIgnoreCase));
                if (user == null || !PasswordHelper.VerifyPassword(loginData.password, user.PasswordHash))
                {
                    response.StatusCode = 401;
                    SendJsonResponse(response, new { error = "Unauthorized", message = "Неверный email или пароль" });
                    return;
                }

                // Генерация JWT
                var token = GenerateJwtToken(user);
                var expiresAt = DateTime.UtcNow.AddMinutes(JwtExpirationMinutes);

                response.StatusCode = 200;
                SendJsonResponse(response, new
                {
                    token = token,
                    email = user.Email,
                    name = user.Name,
                    expiresAt = expiresAt
                });
                Console.WriteLine($"[AUTH] Вход выполнен: {user.Email}");
            }
            catch (Exception ex)
            {
                response.StatusCode = 400;
                SendJsonResponse(response, new { error = "Bad request", message = ex.Message });
            }
        }

        static string GenerateJwtToken(User user)
        {
            var key = Encoding.UTF8.GetBytes(JwtSecret);
            var credentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256);

            var claims = new[]
            {
                new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Email, user.Email),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
                new Claim("name", user.Name ?? "")
            };

            var token = new JwtSecurityToken(
                issuer: JwtIssuer,
                audience: JwtAudience,
                claims: claims,
                expires: DateTime.UtcNow.AddMinutes(JwtExpirationMinutes),
                signingCredentials: credentials
            );

            return new JwtSecurityTokenHandler().WriteToken(token);
        }

        static bool ValidateJwtToken(HttpListenerRequest request, out string errorMessage)
        {
            errorMessage = "Требуется авторизация";

            var authHeader = request.Headers["Authorization"];
            if (string.IsNullOrEmpty(authHeader) || !authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                errorMessage = "Отсутствует заголовок Authorization: Bearer <token>";
                return false;
            }

            var token = authHeader.Substring("Bearer ".Length).Trim();

            try
            {
                var key = Encoding.UTF8.GetBytes(JwtSecret);
                var validationParams = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ValidIssuer = JwtIssuer,
                    ValidAudience = JwtAudience,
                    IssuerSigningKey = new SymmetricSecurityKey(key),
                    ClockSkew = TimeSpan.Zero
                };

                var handler = new JwtSecurityTokenHandler();
                handler.ValidateToken(token, validationParams, out _);

                return true;
            }
            catch (SecurityTokenExpiredException)
            {
                errorMessage = "Срок действия токена истёк";
                return false;
            }
            catch (SecurityTokenInvalidSignatureException)
            {
                errorMessage = "Неверная подпись токена";
                return false;
            }
            catch (SecurityTokenInvalidIssuerException)
            {
                errorMessage = "Неверный издатель токена";
                return false;
            }
            catch (SecurityTokenInvalidAudienceException)
            {
                errorMessage = "Неверная аудитория токена";
                return false;
            }
            catch (Exception)
            {
                errorMessage = "Невалидный токен";
                return false;
            }
        }

        static void HandleTasksRequest(HttpListenerRequest request, HttpListenerResponse response, string[] segments)
        {
            string method = request.HttpMethod;

            if (method == "GET" && segments.Length == 2)
            {
                response.StatusCode = 200;
                SendJsonResponse(response, _tasks);
                return;
            }

            if (method == "GET" && segments.Length == 3 && int.TryParse(segments[2], out int id))
            {
                var task = _tasks.FirstOrDefault(t => t.Id == id);
                if (task != null)
                {
                    response.StatusCode = 200;
                    SendJsonResponse(response, task);
                }
                else
                {
                    response.StatusCode = 404;
                    SendJsonResponse(response, new { error = "Task not found" });
                }
                return;
            }

            if (method == "POST" && segments.Length == 2)
            {
                try
                {
                    using var reader = new StreamReader(request.InputStream, request.ContentEncoding);
                    string body = reader.ReadToEnd();
                    var newTask = JsonSerializer.Deserialize<TaskItem>(body);

                    if (string.IsNullOrEmpty(newTask?.Title))
                    {
                        response.StatusCode = 400;
                        SendJsonResponse(response, new { error = "Empty title" });
                        return;
                    }
                    if (newTask.Title.Length > 100)
                    {
                        response.StatusCode = 400;
                        SendJsonResponse(response, new { error = "Title is too long" });
                        return;
                    }

                    newTask.Id = _tasks.Any() ? _tasks.Max(t => t.Id) + 1 : 1;
                    _tasks.Add(newTask);

                    response.StatusCode = 201;
                    SendJsonResponse(response, newTask);
                    Console.WriteLine($"[TASKS] Создана задача #{newTask.Id}: {newTask.Title}");
                }
                catch
                {
                    response.StatusCode = 400;
                    SendJsonResponse(response, new { error = "Invalid JSON format" });
                }
                return;
            }

            if (method == "PUT" && segments.Length == 3 && int.TryParse(segments[2], out int updateId))
            {
                var existingTask = _tasks.FirstOrDefault(t => t.Id == updateId);
                if (existingTask == null)
                {
                    response.StatusCode = 404;
                    SendJsonResponse(response, new { error = "Task not found" });
                    return;
                }

                try
                {
                    using var reader = new StreamReader(request.InputStream, request.ContentEncoding);
                    string body = reader.ReadToEnd();
                    var updatedTask = JsonSerializer.Deserialize<TaskItem>(body);

                    if (updatedTask != null)
                    {
                        if (!string.IsNullOrEmpty(updatedTask.Title))
                        {
                            if (updatedTask.Title.Length > 100)
                            {
                                response.StatusCode = 400;
                                SendJsonResponse(response, new { error = "Title is too long" });
                                return;
                            }
                            existingTask.Title = updatedTask.Title;
                        }
                        existingTask.Description = updatedTask.Description ?? existingTask.Description;
                        existingTask.IsCompleted = updatedTask.IsCompleted;

                        response.StatusCode = 200;
                        SendJsonResponse(response, existingTask);
                        Console.WriteLine($"[TASKS] Обновлена задача #{updateId}");
                    }
                }
                catch
                {
                    response.StatusCode = 400;
                    SendJsonResponse(response, new { error = "Invalid JSON format" });
                }
                return;
            }

            if (method == "DELETE" && segments.Length == 3 && int.TryParse(segments[2], out int deleteId))
            {
                var taskToRemove = _tasks.FirstOrDefault(t => t.Id == deleteId);
                if (taskToRemove != null)
                {
                    _tasks.Remove(taskToRemove);
                    response.StatusCode = 204;
                    Console.WriteLine($"[TASKS] Удалена задача #{deleteId}");
                }
                else
                {
                    response.StatusCode = 404;
                    SendJsonResponse(response, new { error = "Task not found" });
                }
                return;
            }

            response.StatusCode = 405;
            SendJsonResponse(response, new { error = "Method not allowed" });
        }

        static void HandleErrorsRequest(HttpListenerRequest request, HttpListenerResponse response, string[] segments)
        {
            if (request.HttpMethod == "GET" && segments.Length == 2)
            {
                response.StatusCode = 200;
                SendJsonResponse(response, errors);
            }
            else
            {
                response.StatusCode = 400;
                SendJsonResponse(response, new { error = "Method not allowed" });
            }
        }

        static void SendJsonResponse(HttpListenerResponse response, object data)
        {
            string jsonString = JsonSerializer.Serialize(data);
            byte[] buffer = Encoding.UTF8.GetBytes(jsonString);

            response.ContentType = "application/json; charset=utf-8";
            response.ContentEncoding = Encoding.UTF8;
            response.ContentLength64 = buffer.Length;
            response.OutputStream.Write(buffer, 0, buffer.Length);
        }

        static List<TaskItem> _tasks = new()
        {
            new() { Id = 1, Title = "Сделать лабораторную работу", IsCompleted = false },
            new() { Id = 2, Title = "Проверить почту", IsCompleted = true },
            new() { Id = 3, Title = "Купить продукты", IsCompleted = false }
        };

        static List<User> _users = new();

        static List<Error> errors = new();
    }

    public class AuthRequest
    {
        public string email { get; set; } = string.Empty;
        public string password { get; set; } = string.Empty;
        public string? name { get; set; }
    }
}