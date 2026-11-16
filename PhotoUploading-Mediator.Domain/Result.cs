using System;
using System.Collections.Generic;
using System.Text;

namespace PhotoUploading_Mediator.Domain;

public class Result<T>
{
    public bool IsSuccess { get; set; }
    public ResultStatus Status { get; set; }
    public string Message { get; set; } = string.Empty;
    public T? Data { get; set; }

    public static Result<T> Success(T? data, string message = "Success")
    {
        return new Result<T>
        {
            IsSuccess = true,
            Status = ResultStatus.Success,
            Message = message,
            Data = data
        };
    }

    public static Result<T> Failure(string message)
    {
        return new Result<T>
        {
            IsSuccess = false,
            Status = ResultStatus.Failure,
            Message = message
        };
    }

    public static Result<T> NotFound(string message)
    {
        return new Result<T>
        {
            IsSuccess = true,
            Status = ResultStatus.NotFound,
            Message = message
        };
    }

    public static Result<T> ValidationError(string message)
    {
        return new Result<T>
        {
            IsSuccess = false,
            Status = ResultStatus.ValidationError,
            Message = message
        };
    }

    public static Result<T> SystemError(string message)
    {
        return new Result<T>
        {
            IsSuccess = false,
            Status = ResultStatus.SystemError,
            Message = message
        };
    }
}


public enum ResultStatus
{
    None,
    Success,
    Failure,
    NotFound,
    ValidationError,
    SystemError
}