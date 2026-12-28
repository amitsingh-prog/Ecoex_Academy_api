using Ecoeex_Academy_Api.Model;
using Microsoft.AspNetCore.Mvc;
using System;
using static Ecoeex_Academy_Api.Services.Email_Services;

namespace Ecoeex_Academy_Api.Services
{
    public interface IEmail_Services
    {
        public Task<Response> SendOtpAsync(string email, string purpose, string targetType);
        public Task<Response> VerifyOtpAsync(string email, string otp, string purpose);

        public Task<Response> SendRegistrationSuccessEmailAsync(string email, string name);

        Task<Response> SendPaymentSuccessEmailAsync(int PaymentId);
        Task<Response> SendPaymentApprovedEmailAsync(int PaymentId);
        Task<byte[]?> GetPaymentReceiptAsync(int PaymentId);
        Task<Response> SendPaymentRejectEmailAsync(int PaymentId);

        Task<Response> SendZoomLinkEmail(int userId, string zoomLink, string courseName, DateTime startDateTime, DateTime? endDateTime);
        Task<Response> SendSessionZoomEmail(int userId, CourseSession session, string courseName);
        Task<Response> SendSessionReminderEmail(int userId, CourseSession session, string courseName);

        Task<Response> SendCertificateEmail(int userId, string certificateId, string courseName, string? certificateFilePath);

    }
}
