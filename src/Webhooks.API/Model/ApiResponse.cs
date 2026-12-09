using System.Text.Json.Serialization;

namespace Webhooks.API.Model;

public class ApiResponse<T>
{
    public string Code { get; set; }
    public string Message { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public T? Data { get; set; }

    public ApiResponse(string code, string message, T? data = default)
    {
        Code = code;
        Message = message;
        Data = data;
    }

    public static ApiResponse<T> Success(string message, T data, string code = "SUCCESS")
    {
        return new ApiResponse<T>(code, message, data);
    }

    public static ApiResponse<T> Failure(string code, string message, T? data = default)
    {
        return new ApiResponse<T>(code, message, data);
    }
}
