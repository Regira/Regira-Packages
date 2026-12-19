using Microsoft.AspNetCore.Mvc;
using Regira.Entities.Web.Controllers.Abstractions;
using Testing.Library.Contoso;

namespace Entities.TestApi.Controllers;

// Entity-typed on purpose, the prototype case: startup validation warns for it in Development. An API declares DTOs.
[ApiController]
[Route("departments")]
public class DepartmentController : EntityControllerBase<Department>;