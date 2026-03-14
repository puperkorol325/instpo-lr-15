using System.Net;
using System.Text;
using System.Text.Json;

namespace lr10_2
{
    class Program
    {
        static void Main(string[] args)
        {
            HttpListener httpListener = new HttpListener();
            httpListener.Prefixes.Add("http://localhost:5000/");

            try
            {
                httpListener.Start();
                Console.WriteLine("Сервер запущен. Ожидание запросов на http://localhost:5000/");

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
                            Console.WriteLine($"Ошибка обработки запроса: {ex.Message}");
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

            Console.WriteLine($"Получен запрос: {request.HttpMethod} {request.RawUrl}");

            try
            {
                string[] segments = request.Url.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);

                if (segments.Length == 0 || segments[0].ToLower() == "tasks")
                {
                    HandleTasksRequest(request, response, segments);
                }
                else if (segments.Length == 0 || segments[0].ToLower() == "errors")
                {
                    HandleErrorsRequest(request, response, segments);
                }
                else
                {
                    response.StatusCode = 404;
                    errors.Add(new Error("Endpoint", "Конечная точка не найдены"));
                    SendResponse(response, new { error = "Endpoint not found" });
                }
            }
            catch (Exception ex)
            {
                response.StatusCode = 500;
                errors.Add(new Error("Server", "Ошибка сервера"));
                SendResponse(response, new { error = "Internal server error", details = ex.Message });
            }
            finally
            {
                response.Close();
            }
        }

        static void HandleErrorsRequest(HttpListenerRequest request, HttpListenerResponse response, string[] segments)
        {
            string method = request.HttpMethod;

            if (method == "GET" && segments.Length == 1)
            {
                response.StatusCode = 200;
                SendResponse(response, errors);
            }else
            {
                response.StatusCode = 400;
                errors.Add(new Error("Server", "Метод не найден или неверный URL"));
                SendResponse(response, new { error = "Method not found" });
            }
        }

        static void HandleTasksRequest(HttpListenerRequest request, HttpListenerResponse response, string[] segments)
        {
            string method = request.HttpMethod;

            if (method == "GET" && segments.Length == 1)
            {
                response.StatusCode = 200;
                SendResponse(response, _tasks);
            }

            else if (method == "GET" && segments.Length == 2 && int.TryParse(segments[1], out int id))
            {
                var task = _tasks.FirstOrDefault(t => t.Id == id);
                if (task != null)
                {
                    response.StatusCode = 200;
                    SendResponse(response, task);
                }
                else
                {
                    response.StatusCode = 404;
                    errors.Add(new Error("Tasks", "Задача не найдена"));
                    SendResponse(response, new { error = "Task not found" });
                }
            }

            else if (method == "POST" && segments.Length == 1)
            {
                try
                {
                    using (var reader = new StreamReader(request.InputStream, request.ContentEncoding))
                    {
                        string body = reader.ReadToEnd();
                        var newTask = JsonSerializer.Deserialize<TaskItem>(body);

                        if (string.IsNullOrEmpty(newTask?.Title))
                        {
                            errors.Add(new Error("Title", "Пустое название"));
                            response.StatusCode = 400;
                            SendResponse(response, new { error = "Empty title" });
                        }else if (newTask?.Title.Length > 100)
                        {
                            errors.Add(new Error("Title", "Слишком длинное название"));
                            response.StatusCode = 400;
                            SendResponse(response, new { error = "Title is too long" });
                        }

                        if (newTask != null)
                        {
                            newTask.Id = _tasks.Max(t => t.Id) + 1;
                            _tasks.Add(newTask);

                            response.StatusCode = 201;
                            SendResponse(response, newTask);
                        }
                        else
                        {
                            response.StatusCode = 400;
                            errors.Add(new Error("Data", "Неверный формат данных"));
                            SendResponse(response, new { error = "Invalid task data" });
                        }
                    }
                }
                catch
                {
                    response.StatusCode = 400;
                    errors.Add(new Error("JSON", "Неверный формат данных"));
                    SendResponse(response, new { error = "Invalid JSON format" });
                }
            }

            else if (method == "PUT" && segments.Length == 2 && int.TryParse(segments[1], out int updateId))
            {
                var existingTask = _tasks.FirstOrDefault(t => t.Id == updateId);
                if (existingTask != null)
                {
                    try
                    {
                        using (var reader = new StreamReader(request.InputStream, request.ContentEncoding))
                        {
                            string body = reader.ReadToEnd();
                            var updatedTask = JsonSerializer.Deserialize<TaskItem>(body);

                            if (string.IsNullOrEmpty(updatedTask?.Title))
                            {
                                errors.Add(new Error("Title", "Пустое название"));
                                response.StatusCode = 400;
                                SendResponse(response, new { error = "Empty title" });
                            }
                            else if (updatedTask?.Title.Length > 100)
                            {
                                errors.Add(new Error("Title", "Слишком длинное название"));
                                response.StatusCode = 400;
                                SendResponse(response, new { error = "Title is too long" });
                            }

                            if (updatedTask != null)
                            {
                                existingTask.Title = updatedTask.Title ?? existingTask.Title;
                                existingTask.IsCompleted = updatedTask.IsCompleted;
                                existingTask.Description = updatedTask.Description ?? existingTask.Description;

                                response.StatusCode = 200;
                                SendResponse(response, existingTask);
                            }
                            else
                            {
                                response.StatusCode = 400;
                                errors.Add(new Error("Data", "Неверный формат данных"));
                                SendResponse(response, new { error = "Invalid task data" });
                            }
                        }
                    }
                    catch
                    {
                        response.StatusCode = 400;
                        errors.Add(new Error("JSON", "Неверный формат данных"));
                        SendResponse(response, new { error = "Invalid JSON format" });
                    }
                }
                else
                {
                    response.StatusCode = 404;
                    errors.Add(new Error("Tasks", "Задача не найдена"));
                    SendResponse(response, new { error = "Task not found" });
                }
            }

            else if (method == "DELETE" && segments.Length == 2 && int.TryParse(segments[1], out int deleteId))
            {
                var taskToRemove = _tasks.FirstOrDefault(t => t.Id == deleteId);
                if (taskToRemove != null)
                {
                    _tasks.Remove(taskToRemove);
                    response.StatusCode = 204;
                }
                else
                {
                    response.StatusCode = 404;
                    errors.Add(new Error("Tasks", "Задача не найдена"));
                    SendResponse(response, new { error = "Task not found" });
                }
            }

            else
            {
                response.StatusCode = 405;
                errors.Add(new Error("Server", "Метод не найден или неверный URL"));
                SendResponse(response, new { error = "Method not allowed or invalid URL" });
            }
        }

        static void SendResponse(HttpListenerResponse response, object data)
        {
            string jsonString = JsonSerializer.Serialize(data);
            byte[] buffer = Encoding.UTF8.GetBytes(jsonString);

            response.ContentType = "application/json; charset=utf-8";
            response.ContentEncoding = Encoding.UTF8;
            response.ContentLength64 = buffer.Length;

            response.OutputStream.Write(buffer, 0, buffer.Length);
        }

        static List<TaskItem> _tasks = new List<TaskItem>
        {
            new TaskItem { Id = 1, Title = "Сделать лабораторную работу", IsCompleted = false },
            new TaskItem { Id = 2, Title = "Проверить почту", IsCompleted = true },
            new TaskItem { Id = 3, Title = "Купить продукты", IsCompleted = false }
        };

        static List<Error> errors = new List<Error>();
    }

}