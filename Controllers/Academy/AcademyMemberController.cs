using Ecoex_Academy_Api.Services.Activity;
using Ecoeex_Academy_Api.Data;
using Ecoeex_Academy_Api.Model;
using Ecoeex_Academy_Api.Services;
using Ecoex_Academy_Api.Model;
using Ecoex_Academy_Api.Models;
using Ecoex_Academy_Api.Services.Academy;
using Ecoex_Academy_Api.Services.Mailing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QRCoder;
using System.Security.Claims;
using System.Text.RegularExpressions;

namespace Ecoex_Academy_Api.Controllers.Academy
{
    // Moved from the Academy site's page handlers. The JSON returned is unchanged.
    // No [ApiController]: the handlers give their own messages for missing values.
    [Route("api/academy/me")]
    [Authorize(AuthenticationSchemes = StudentTokens.Scheme, Roles = StudentTokens.Role)]
    public class AcademyMemberController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly IEmail_Services _emailService;
        private readonly IFileUploadService _fileUploadService;
        private readonly OrderLink _link;
        private readonly IConfiguration _config;
        private readonly ILogger<AcademyMemberController> _logger;

        private readonly ActivityLogger _activity;
        private readonly MailQueue _queue;

        public AcademyMemberController(AppDbContext context, IEmail_Services emailService, IFileUploadService fileUploadService, OrderLink link, IConfiguration config, ILogger<AcademyMemberController> logger,
            ActivityLogger activity, MailQueue queue)
        {
            _queue = queue;
            _activity = activity;
            _context = context;
            _emailService = emailService;
            _fileUploadService = fileUploadService;
            _link = link;
            _config = config;
            _logger = logger;
        }

        private int GetUserId()
        {
            var userIdString =
                User.FindFirstValue(ClaimTypes.NameIdentifier);

            if (!int.TryParse(userIdString, out int userId))
            {
                throw new UnauthorizedAccessException(
                    "User authentication is invalid.");
            }

            return userId;
        }

        private async Task<string?> GetUserEmailAsync(int userId)
        {
            return await _context.tb_Users
                .Where(x => x.UserId == userId)
                .Select(x => x.Email)
                .FirstOrDefaultAsync();
        }

        private static bool EmailIndicatesSpaStudent(string? email)
        {
            if (string.IsNullOrWhiteSpace(email))
                return false;

            return email.Trim().EndsWith(
                "@spa.ac.in",
                StringComparison.OrdinalIgnoreCase);
        }

        // The site ends its own session; this records that the user signed out.
        [HttpPost("logout")]
        public async Task<IActionResult> Logout()
        {
            HttpContext.Items[ActivityLogger.Logged] = true;
            await _activity.WriteAsync("Logout", "account");
            return new JsonResult(new { success = true });
        }

        [HttpGet("courses")]
        public async Task<IActionResult> MyCourses()
        {
            var origin = $"{Request.Scheme}://{Request.Host}";
            try
            {
                // [Authorize] already protects this handler.
                // Get the logged-in user's ID from claims.

                var userId = GetUserId();

                // =================================================
                // GET PURCHASED COURSE IDs
                // =================================================

                var purchasedCourseIds =
                    await _context.tb_Orders

                    .Where(o =>
                        o.PayerUserId == userId &&
                        o.Status == "Paid"
                    )

                    .SelectMany(o => o.OrderCourses)

                    .Select(oc => oc.CourseID)

                    .Distinct()

                    .ToListAsync();

                // =================================================
                // MY COURSES
                // =================================================

                var myCourses =
                    await _context.tb_Courses

                    // A completed course is still listed (shown as "Course Completed"), as on the home page.
                    .Where(c =>
                        (c.IsActive || c.Status == "Completed") &&
                        purchasedCourseIds.Contains(
                            c.CourseID
                        )
                    )

                    .OrderByDescending(c => c.CourseID)

                    .Select(c => new
                    {
                        courseID = c.CourseID,

                        courseCode = c.CourseCode,

                        name = c.Name,

                        description = c.Description,

                        price = c.Price,

                        oldPrice = c.OldPrice,

                        thumbnailUrl = CourseImage.Url(origin, c.ThumbnailUrl),

                        batchStartDate = c.BatchStartDate,

                        status = c.Status,

                        zoomMeetingId = c.ZoomMeetingId
                    })

                    .ToListAsync();

                // =================================================
                // AVAILABLE COURSES
                // =================================================

                var availableCourses =
                    await _context.tb_Courses

                    .Where(c =>
                        (c.IsActive || c.Status == "Completed") &&
                        c.Intrested != 2 &&
                        !purchasedCourseIds.Contains(
                            c.CourseID
                        )
                    )

                    .OrderByDescending(c => c.CourseID)

                    .Select(c => new
                    {
                        courseID = c.CourseID,

                        courseCode = c.CourseCode,

                        name = c.Name,

                        description = c.Description,

                        price = c.Price,

                        oldPrice = c.OldPrice,

                        thumbnailUrl = CourseImage.Url(origin, c.ThumbnailUrl),

                        batchStartDate = c.BatchStartDate,

                        status = c.Status
                    })

                    .ToListAsync();

                // =================================================
                // RESPONSE
                // =================================================

                return new JsonResult(new
                {
                    success = true,

                    myCourses,

                    availableCourses
                });
            }
            catch (UnauthorizedAccessException)
            {
                return new JsonResult(new
                {
                    success = false,

                    authenticated = false,

                    message =
                        "User authentication is invalid."
                });
            }
            catch (Exception ex)
            {
                return new JsonResult(new
                {
                    success = false,

                    message = ex.Message
                });
            }
        }

        /// <summary>Records that the signed-in user is interested in a course. Asking again only updates the date.</summary>
        [HttpPost("interests/{courseId:int}")]
        public async Task<JsonResult> SaveInterest(int courseId)
        {
            try
            {
                var userId = GetUserId();

            var course = await _context.tb_Courses.AsNoTracking()
                .Where(x => x.CourseID == courseId && x.Intrested == 2)
                .Select(x => new { x.Name })
                .FirstOrDefaultAsync();
            if (course == null)
                return new JsonResult(new { success = false, message = "This course is not open for interest." });

            var now = DateTime.UtcNow;
            var row = await _context.UserInterestedCourses
                .FirstOrDefaultAsync(x => x.UserId == userId && x.CourseID == courseId);
            var added = row == null;
            if (row == null)
                _context.UserInterestedCourses.Add(new UserInterestedCourse
                {
                    UserId = userId, CourseID = courseId, CreatedAt = now, UpdatedAt = now
                });
            else
                row.UpdatedAt = now;

           
                await _context.SaveChangesAsync();

                return new JsonResult(new
                {
                    success = true,
                    message = $"Thank you! We have noted your interest in {course.Name}."
                });

            }
            catch (Exception ex)  
            {
                return new JsonResult(new
                {
                    success = false,
                    message = $"Exception error occurred."
                });
            }

       
        }

        [HttpGet("catalogue")]
        public async Task<JsonResult> Catalogue([FromQuery] int? CourseId = null)
        {
            var origin = $"{Request.Scheme}://{Request.Host}";
            var userId = GetUserId();

            var purchasedCourseIds = await _context.tb_OrderCourses
                .Where(oc =>
                    _context.tb_Orders.Any(o =>
                        o.OrderId == oc.OrderId &&
                        o.PayerUserId == userId &&
                        o.Status == "Paid"
                    )
                )
                .Select(oc => oc.CourseID)
                .ToListAsync();


            var courses = await _context.tb_Courses
                .Where(x =>
                    x.IsActive &&

                    // If CourseId is provided, return only that course
                    (CourseId == null || x.CourseID == CourseId) &&
                    x.Intrested != 2 &&

                    // Don't show already purchased courses
                    !purchasedCourseIds.Contains(x.CourseID)
                )
                .Select(x => new
                {
                    x.CourseID,
                    x.Name,
                    x.Description,
                    x.Price,
                    x.OldPrice,
                    ThumbnailUrl = CourseImage.Url(origin, x.ThumbnailUrl)
                })
                .ToListAsync();


            return new JsonResult(new
            {
                success = true,
                data = courses
            });
        }

        private static decimal GetEffectiveCoursePrice(decimal originalPrice) =>
            CoursePricing.EffectivePrice(originalPrice);

        [HttpPost("orders")]
        public async Task<JsonResult> CreateOrder(
            [FromBody] OrderRequest model)
        {
            try
            {
                var userId = GetUserId();

                // userId is guaranteed by GetUserId (exception thrown if invalid)
                var email = await GetUserEmailAsync(userId);
                var spaStudent = EmailIndicatesSpaStudent(email);

                var courses = await _context.tb_Courses
                    .Where(x =>
                        model.CourseIds.Contains(x.CourseID) &&
                        x.IsActive)
                    .ToListAsync();

                if (!courses.Any())
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = "Please select at least one course."
                    });
                }

                if (courses.Any(x => x.Intrested == 2))
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = "This course is not open for enrolment yet."
                    });
                }

                // ==========================================
                // COURSE PRICE
                // ==========================================

                decimal perPersonAmount = courses.Sum(x =>
                    GetEffectiveCoursePrice(x.Price)
                );

                // ==========================================
                // COURSE DISCOUNT
                // Spa_student: ₹5,500 per selected course
                // Regular: ₹2,000 if 2 or more courses (flat)
                // ==========================================

                decimal courseDiscount = CoursePricing.CourseDiscount(spaStudent, courses.Count);

                int groupSize = 1;

                if (model.OrderType == "Group")
                {
                    groupSize = model.GroupSize;

                    if (groupSize < 5)
                    {
                        return new JsonResult(new
                        {
                            success = false,
                            message = "Minimum 5 members are required."
                        });
                    }
                }

                // ==========================================
                // TOTAL COURSE PRICE
                // ==========================================

                decimal courseTotal =
                    perPersonAmount * groupSize;

                // ==========================================
                // TOTAL COURSE DISCOUNT
                // ==========================================

                decimal totalCourseDiscount =
                    courseDiscount * groupSize;

                decimal amountAfterCourseDiscount =
                    courseTotal - totalCourseDiscount;

                if (amountAfterCourseDiscount < 0)
                {
                    amountAfterCourseDiscount = 0;
                }

                // ==========================================
                // GROUP DISCOUNT
                // ==========================================

                decimal groupDiscountPercent = 0;

                if (model.OrderType == "Group" &&
                    groupSize >= 5)
                {
                    groupDiscountPercent = 25;
                }

                decimal groupDiscountAmount =
                    amountAfterCourseDiscount *
                    groupDiscountPercent / 100;

                // ==========================================
                // TAXABLE AMOUNT
                // ==========================================

                decimal taxableAmount =
                    amountAfterCourseDiscount -
                    groupDiscountAmount;

                // ==========================================
                // GST 18%
                // ==========================================

                decimal gstPercent = 18;

                decimal gstAmount =
                    taxableAmount * gstPercent / 100;

                // ==========================================
                // FINAL TOTAL
                // ==========================================

                decimal totalAmount =
                    taxableAmount + gstAmount;

                // ==========================================
                // CREATE ORDER
                // ==========================================

                var order = new Order
                {
                    PayerUserId = userId,
                    GroupId = model.GroupId,
                    OrderType = model.OrderType,
                    GroupSizeAtPurchase = groupSize,
                    PerPersonAmount = perPersonAmount,
                    DiscountPercentApplied = groupDiscountPercent,
                    TotalAmount = totalAmount,
                    Status = "Pending",
                    CreatedAt = DateTime.Now
                };

                _context.tb_Orders.Add(order);

                await _context.SaveChangesAsync();

                // ==========================================
                // ORDER COURSES
                // ==========================================

                foreach (var course in courses)
                {
                    _context.tb_OrderCourses.Add(
                        new OrderCourse
                        {
                            OrderId = order.OrderId,
                            CourseID = course.CourseID
                        });
                }

                await _context.SaveChangesAsync();

                var orderEncript = _link.Encrypt(order.OrderId.ToString());

                return new JsonResult(new
                {
                    success = true,
                    orderEncript = orderEncript,
                    //orderId = order.OrderId,
                    courseAmount = courseTotal,
                    courseDiscount = totalCourseDiscount,
                    groupDiscountPercent = groupDiscountPercent,
                    groupDiscountAmount = groupDiscountAmount,
                    taxableAmount = taxableAmount,
                    gstPercent = gstPercent,
                    gstAmount = gstAmount,
                    totalAmount = totalAmount
                });
            }
            catch (Exception ex)
            {
                return new JsonResult(new
                {
                    success = false,
                    message = ex.Message
                });
            }
        }

        [HttpPost("groups")]
        public async Task<JsonResult> CreateGroup([FromBody] CreateGroupRequest model)
        {
            try
            {
                var userId = GetUserId();

                if (userId <= 0)
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = "Please login first."
                    });
                }

                var group = new RegistrationGroup
                {
                    GroupCode = Guid.NewGuid().ToString("N")[..8].ToUpper(),
                    Status = "Pending",
                    CreatedAt = DateTime.Now
                };

                _context.tb_RegistrationGroups.Add(group);

                await _context.SaveChangesAsync();

                _context.tb_RegistrationGroupMembers.Add(new RegistrationGroupMember
                {
                    GroupId = group.GroupId,
                    PrimaryUserId = userId,
                    MemberUserId = userId,
                    CreatedAt = DateTime.Now
                });

                // Validate all emails first
                foreach (var item in model.Members)
                {
                    bool emailExists = await _context.tb_Users
                        .AnyAsync(x => x.Email == item.Email);

                    if (emailExists)
                    {
                        return new JsonResult(new
                        {
                            success = false,
                            message = $"The email '{item.Email}' is already registered."
                        });
                    }
                }

                // Save all members
                foreach (var item in model.Members)
                {
                    var user = new User
                    {
                        Name = item.Name,
                        Email = item.Email,
                        Mobile = item.Mobile,
                        RegistrationType = "Group",
                        UserType = "Member",
                        AuthProvider = "Email",
                        EmailVerified = false,
                        MobileVerified = false,
                        CreatedAt = DateTime.Now
                    };

                    _context.tb_Users.Add(user);
                    await _context.SaveChangesAsync();

                    _context.tb_RegistrationGroupMembers.Add(new RegistrationGroupMember
                    {
                        GroupId = group.GroupId,
                        PrimaryUserId = userId,
                        MemberUserId = user.UserId,
                        CreatedAt = DateTime.Now
                    });
                }

                await _context.SaveChangesAsync();

                return new JsonResult(new
                {
                    success = true,
                    groupId = group.GroupId,
                    groupCode = group.GroupCode
                });
            }
            catch (Exception ex)
            {
                return new JsonResult(new
                {
                    success = false,
                    message = ex.Message
                });
            }
        }

        [HttpGet("orders/details")]
        public async Task<IActionResult> OrderDetails(
            string orderEncript)
        {
            try
            {
                // =================================================
                // 1. VALIDATE ENCRYPTED ORDER ID
                // =================================================

                if (string.IsNullOrWhiteSpace(orderEncript))
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = "Invalid order ID."
                    });
                }


                // =================================================
                // 2. DECRYPT ORDER ID
                // =================================================

                int orderId;

                try
                {
                    var decryptedOrderId =
                        _link.Decrypt(
                            orderEncript
                        );

                    if (!int.TryParse(
                            decryptedOrderId,
                            out orderId) ||
                        orderId <= 0)
                    {
                        return new JsonResult(new
                        {
                            success = false,
                            message = "Invalid order ID."
                        });
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(
                        ex,
                        "Invalid encrypted order ID received."
                    );

                    return new JsonResult(new
                    {
                        success = false,
                        message = "Invalid order ID."
                    });
                }


                // =================================================
                // 3. FIND ORDER
                // =================================================

                var order = await _context.tb_Orders
                    .Include(o => o.OrderCourses)
                        .ThenInclude(oc => oc.Course)
                    .FirstOrDefaultAsync(
                        o => o.OrderId == orderId
                    );


                if (order == null)
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = "Order not found."
                    });
                }

                var userId = GetUserId();

            
                // =================================================
                // 4. Mactch the LoggedIn user with the order's userId to ensure that the user is submitting payment for their own order.
                // =================================================

                var objcheck = _context.tb_Orders.FirstOrDefault(x => x.OrderId == orderId && x.PayerUserId == userId);

                if (objcheck == null)
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = "You are not authorized to submit payment for this order."
                    });
                }


                // =================================================
                // 5. COURSE NAMES
                // =================================================

                var courseNames = order.OrderCourses
                    .Where(x => x.Course != null)
                    .Select(x => x.Course.Name)
                    .ToList();


                // =================================================
                // 6. PAYMENT TYPE
                // =================================================

                string paymentType =
                    string.Equals(
                        order.OrderType,
                        "Group",
                        StringComparison.OrdinalIgnoreCase)
                    ? "Group"
                    : "Individual";


                // =================================================
                // 7. UPI DETAILS
                // =================================================

                string upiId = _config["Upi:Id"]!;

                string payeeName = _config["Upi:PayeeName"]!;

                // =================================================
                // 8. GENERATE UPI URL
                // =================================================

                string upiUrl =
                    "upi://pay" +
                    $"?pa={Uri.EscapeDataString(upiId)}" +
                    $"&pn={Uri.EscapeDataString(payeeName)}" +
                    $"&am={order.TotalAmount:F2}" +
                    "&cu=INR";


                // =================================================
                // 9. GENERATE QR CODE
                // =================================================

                using var qrGenerator =
                    new QRCodeGenerator();

                using var qrData =
                    qrGenerator.CreateQrCode(
                        upiUrl,
                        QRCodeGenerator.ECCLevel.Q
                    );

                var qrCode =
                    new PngByteQRCode(qrData);

                byte[] qrBytes =
                    qrCode.GetGraphic(10);

                string qrBase64 =
                    Convert.ToBase64String(qrBytes);

                string qrImage =
                    $"data:image/png;base64,{qrBase64}";


                // =================================================
                // 10. RESPONSE DATA
                // =================================================

                var data = new
                {
                    orderId = order.OrderId,

                    courses = courseNames,

                    paymentType = paymentType,

                    groupSize = order.GroupSizeAtPurchase,

                    perPersonAmount = order.PerPersonAmount,

                    discountPercent =
                        order.DiscountPercentApplied,

                    totalAmount = order.TotalAmount,

                    status = order.Status,

                    qrCode = qrImage,

                    upiId = upiId,

                    payeeName = payeeName,

                    upiUrl = upiUrl
                };


                return new JsonResult(new
                {
                    success = true,
                    data = data
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Unexpected error while retrieving order details."
                );

                return new JsonResult(new
                {
                    success = false,
                    message =
                        "Something went wrong while loading order details."
                });
            }
        }

        [HttpPost("orders/payment")]
        public async Task<IActionResult> SubmitPayment(
            [FromForm] SubmitUtrRequest request)
        {
            try
            {
                // =================================================
                // 1. VALIDATE REQUEST
                // =================================================

                if (request == null)
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = "Invalid request."
                    });
                }

                if (string.IsNullOrWhiteSpace(
                        request.orderEncript))
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = "Order ID is required."
                    });
                }


                if (string.IsNullOrWhiteSpace(request.Utr))
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message =
                            "UTR / Transaction ID is required."
                    });
                }


                if (string.IsNullOrWhiteSpace(request.State))
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = "State is required."
                    });
                }


                // =================================================
                // 2. CLEAN INPUT
                // =================================================

                string utr = request.Utr.Trim();

                string state = request.State.Trim();


                // =================================================
                // 3. VALIDATE UTR LENGTH
                // =================================================

                if (utr.Length < 6 || utr.Length > 50)
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message =
                            "Invalid UTR / Transaction ID."
                    });
                }


                // =================================================
                // 4. VALIDATE UTR CHARACTERS
                // =================================================

                if (!Regex.IsMatch(
                        utr,
                        @"^[A-Za-z0-9]+$"))
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message =
                            "UTR / Transaction ID contains invalid characters."
                    });
                }


                // =================================================
                // 5. VALIDATE STATE
                // =================================================

                if (state.Length > 100)
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = "Invalid state."
                    });
                }


                // =================================================
                // 6. VALIDATE PAYMENT IMAGE
                // =================================================

                if (request.PaymentImage == null ||
                    request.PaymentImage.Length == 0)
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message =
                            "Payment screenshot is required."
                    });
                }


                // =================================================
                // 7. DECRYPT ORDER ID
                // =================================================

                int orderId;

                try
                {
                    var decryptedOrderId =
                        _link.Decrypt(
                            request.orderEncript
                        );

                    if (!int.TryParse(
                            decryptedOrderId,
                            out orderId) ||
                        orderId <= 0)
                    {
                        return new JsonResult(new
                        {
                            success = false,
                            message = "Invalid order ID."
                        });
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(
                        ex,
                        "Invalid encrypted order ID submitted."
                    );

                    return new JsonResult(new
                    {
                        success = false,
                        message = "Invalid order ID."
                    });
                }


                // =================================================
                // 8. FIND ORDER
                // =================================================

                var order = await _context.tb_Orders
                    .FirstOrDefaultAsync(
                        x => x.OrderId == orderId
                    );


                if (order == null)
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = "Order not found."
                    });
                }


                // =================================================
                // 10. CHECK EXISTING PAYMENT
                // =================================================

                var userId = GetUserId();

                var existingPayment =
                    await _context.tb_Payments
                        .FirstOrDefaultAsync(
                            x => x.OrderId == orderId &&
                                 x.Order.PayerUserId == userId,
                            cancellationToken: default
                        );


                if (existingPayment != null)
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message =
                            "Payment has already been submitted for this order."
                    });
                }

                // =================================================
                // 11. CHECK DUPLICATE UTR
                // =================================================

                var existingUtr =
                    await _context.tb_Payments
                        .AnyAsync(x => x.Utr == utr);


                if (existingUtr)
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message =
                            "This UTR / Transaction ID has already been submitted."
                    });
                }

                // =================================================
                // 12. Mactch the LoggedIn user with the order's userId to ensure that the user is submitting payment for their own order.
                // =================================================






                var objcheck = _context.tb_Orders.FirstOrDefault(x => x.OrderId == orderId && x.PayerUserId == userId);

                if (objcheck == null)
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = "You are not authorized to submit payment for this order."
                    });
                }

                // =================================================
                // 13. SAVE PAYMENT IMAGE
                // =================================================

                string paymentImagePath;

                try
                {
                    paymentImagePath =
                        await _fileUploadService
                            .SavePaymentImageAsync(
                                request.PaymentImage
                            );
                }
                catch (ArgumentException ex)
                {
                    return new JsonResult(new
                    {
                        success = false,
                        message = ex.Message
                    });
                }
                catch (Exception ex)
                {
                    _logger.LogError(
                        ex,
                        "Payment image upload failed for OrderId {OrderId}",
                        orderId
                    );

                    return new JsonResult(new
                    {
                        success = false,
                        message =
                            "Unable to upload payment screenshot."
                    });
                }


                // =================================================
                // 13. CREATE PAYMENT
                // =================================================

                var payment = new Payment
                {
                    OrderId = order.OrderId,

                    Utr = utr,

                    State = state,

                    PaymentImage = paymentImagePath,

                    Status = "Pending Verification",

                    SubmittedAt = DateTime.UtcNow
                };


                // =================================================
                // 14. SAVE PAYMENT
                // =================================================

                try
                {
                    _context.tb_Payments.Add(payment);

                    await _context.SaveChangesAsync();
                }
                catch (DbUpdateException ex)
                {
                    _logger.LogError(
                        ex,
                        "Database error while saving payment for OrderId {OrderId}",
                        orderId
                    );

                    return new JsonResult(new
                    {
                        success = false,
                        message =
                            "Unable to submit payment. Please try again."
                    });
                }


                // =================================================
                // 15. SEND EMAIL
                // =================================================

                bool emailSent = false;

                try
                {
                    var emailResult = await _queue.SendAsync(
                        job => job.PaymentReceived(payment.PaymentId),
                        () => _emailService.SendPaymentSuccessEmailAsync(payment.PaymentId),
                        "Payment submission email queued.");

                    emailSent = emailResult.Success;
                }
                catch (Exception ex)
                {
                    // Payment has already been saved.
                    // Email failure should NOT make payment fail.

                    _logger.LogError(
                        ex,
                        "Payment saved but email failed. PaymentId: {PaymentId}",
                        payment.PaymentId
                    );
                }


                // =================================================
                // 16. RESPONSE 
                // =================================================

                return new JsonResult(new
                {
                    success = true,

                    message =
                        "Payment submitted successfully. " +
                        "Your payment is pending manual verification.",

                    paymentId = payment.PaymentId,

                    status = payment.Status,

                    emailSent = emailSent
                });
            }
            catch (Exception ex)
            {
                // =================================================
                // GLOBAL EXCEPTION
                // =================================================

                _logger.LogError(
                    ex,
                    "Unexpected error while submitting UTR payment."
                );

                return new JsonResult(new
                {
                    success = false,
                    message =
                        "Something went wrong while submitting payment."
                });
            }
        }

        public class OrderRequest
        {
            public List<int> CourseIds { get; set; } = new();

            // Individual / Group
            public string OrderType { get; set; } = "Individual";

            // Null for Individual
            public int? GroupId { get; set; }

            // 1 for Individual
            public int GroupSize { get; set; } = 1;

            // 0 for Individual
            public decimal DiscountPercent { get; set; } = 0;
        }

        public class GroupMemberModel
        {
            public string Name { get; set; } = "";
            public string Email { get; set; } = "";
            public string Mobile { get; set; } = "";
        }

        public class CreateGroupRequest
        {
            public List<GroupMemberModel> Members { get; set; } = new();
        }

        public class SubmitUtrRequest
        {
            public string orderEncript { get; set; } = string.Empty;

            public string Utr { get; set; } = string.Empty;

            public string State { get; set; } = string.Empty;

            public IFormFile? PaymentImage { get; set; }
        }
    }
}
