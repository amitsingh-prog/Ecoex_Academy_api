using Ecoex_Academy_Api.Services.Admin;
﻿using Ecoeex_Academy_Api.Data;
using Ecoeex_Academy_Api.Services;
using Ecoex_Academy_Api.Enums;
using Ecoex_Academy_Api.Model;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace Ecoex_Academy_Api.Services
{
    public class ReminderService
    {
        private readonly AppDbContext _context;
        private readonly SessionMailer _mailer;

        public ReminderService(
            AppDbContext context,
            SessionMailer mailer)
        {
            _context = context;
            _mailer = mailer;
        }

        public async Task SendScheduledReminder(
     int userId,
     int participantId,
     int courseID,
     DateTime sessionStartDateTime,
     DateTime sessionEndDateTime)
        {
            // Jobs saved earlier carry fixed dates; the session saved by the Admin is used instead.
            var session = await _context.UpcomingSessionAsync(courseID);
            if (session == null) return;

            var user = await _context.PaidUsers(courseID).FirstOrDefaultAsync(x => x.UserId == userId);
            if (user == null || string.IsNullOrWhiteSpace(user.Email)) return;

            await _mailer.SendReminderAsync(user, session);
        }
    }
}
