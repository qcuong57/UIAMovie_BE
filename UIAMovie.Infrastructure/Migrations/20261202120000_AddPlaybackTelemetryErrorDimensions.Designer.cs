using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UIAMovie.Infrastructure.Migrations;

[DbContext(typeof(UIAMovie.Infrastructure.Data.MovieDbContext))]
[Migration("20261202120000_AddPlaybackTelemetryErrorDimensions")]
partial class AddPlaybackTelemetryErrorDimensions
{
}
