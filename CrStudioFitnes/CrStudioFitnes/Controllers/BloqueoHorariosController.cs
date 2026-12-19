using CrStudioFitnes.Data;
using CrStudioFitnes.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using System;
using System.Data;
using System.Linq;
using System.Threading.Tasks;

namespace CrStudioFitnes.Controllers
{
    [Authorize(Roles = "Gestor de Horarios,Administrador")]
    public class BloqueoHorariosController : Controller
    {
        private readonly ApplicationDbContext _context;

        public BloqueoHorariosController(ApplicationDbContext context)
        {
            _context = context;
        }

        // GET: BloqueoHorarios
        public async Task<IActionResult> Index()
        {
            var data = await _context.BloqueosHorarios
                .AsNoTracking()
                .Where(b => b.Activo)
                .Include(b => b.HoraReserva)
                .ToListAsync();

            return View(data);
        }


        // GET: BloqueoHorarios/Create
        public IActionResult Create()
        {
            ViewData["IdHora"] = new SelectList(
                _context.HorasReserva
                    .AsNoTracking()
                    .Where(h => h.Activo)
                    .OrderBy(h => h.Hora),
                "IdHora",
                "Etiqueta"
            );

            return View(new BloqueoHorario());
        }

        // POST: BloqueoHorarios/Create
        // To protect from overposting attacks, enable the specific properties you want to bind to.
        // For more details, see http://go.microsoft.com/fwlink/?LinkId=317598.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create([Bind("IdBloqueoHorario,Fecha,IdHora,Motivo,Activo")] BloqueoHorario bloqueoHorario)
        {
            if (ModelState.IsValid && await GuardarBloqueoAsync(bloqueoHorario, esNuevo: true))
                return RedirectToAction(nameof(Index));

            ViewData["IdHora"] = new SelectList(
                _context.HorasReserva
                    .AsNoTracking()
                    .Where(h => h.Activo)
                    .OrderBy(h => h.Hora),
                "IdHora",
                "Etiqueta",
                bloqueoHorario.IdHora
            );

            return View(bloqueoHorario);
        }

        // GET: BloqueoHorarios/Edit/5
        public async Task<IActionResult> Edit(int? id)
        {
            if (id == null) return NotFound();

            var bloqueoHorario = await _context.BloqueosHorarios.FindAsync(id);
            if (bloqueoHorario == null) return NotFound();

            var horas = await _context.HorasReserva
                .AsNoTracking()
                .Where(h => h.Activo || h.IdHora == bloqueoHorario.IdHora) // ✅ incluye la seleccionada aunque esté inactiva
                .OrderBy(h => h.Hora)
                .ToListAsync();

            ViewData["IdHora"] = new SelectList(horas, "IdHora", "Etiqueta", bloqueoHorario.IdHora);

            return View(bloqueoHorario);
        }

        // POST: BloqueoHorarios/Edit/5
        // To protect from overposting attacks, enable the specific properties you want to bind to.
        // For more details, see http://go.microsoft.com/fwlink/?LinkId=317598.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, [Bind("IdBloqueoHorario,Fecha,IdHora,Motivo,Activo")] BloqueoHorario bloqueoHorario)
        {
            if (id != bloqueoHorario.IdBloqueoHorario) return NotFound();

            if (ModelState.IsValid)
            {
                try
                {
                    if (await GuardarBloqueoAsync(bloqueoHorario, esNuevo: false))
                        return RedirectToAction(nameof(Index));
                }
                catch (DbUpdateConcurrencyException)
                {
                    if (!BloqueoHorarioExists(bloqueoHorario.IdBloqueoHorario))
                        return NotFound();
                    throw;
                }
            }

            var horas = await _context.HorasReserva
                .AsNoTracking()
                .Where(h => h.Activo || h.IdHora == bloqueoHorario.IdHora) // ✅
                .OrderBy(h => h.Hora)
                .ToListAsync();

            ViewData["IdHora"] = new SelectList(horas, "IdHora", "Etiqueta", bloqueoHorario.IdHora);

            return View(bloqueoHorario);
        }

        // Consulta anticipada para el aviso en los formularios de creación y edición.
        [HttpGet]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IActionResult> GetConflictos(DateTime? fecha, int? idHora)
        {
            if (!ModelState.IsValid)
                return BadRequest(new { message = "La fecha o la hora no son válidas." });

            var cantidad = await ContarReservasEnConflictoAsync(fecha, idHora);
            return Json(new { cantidad, message = MensajeConflicto(cantidad) });
        }

        private async Task<bool> GuardarBloqueoAsync(BloqueoHorario bloqueo, bool esNuevo)
        {
            if (!bloqueo.Fecha.HasValue && !bloqueo.IdHora.HasValue)
            {
                ModelState.AddModelError(string.Empty, "Seleccioná una fecha, una hora o ambas.");
                return false;
            }

            bloqueo.Fecha = bloqueo.Fecha?.Date;
            var strategy = _context.Database.CreateExecutionStrategy();

            // Usar la misma protección de concurrencia que la creación de reservas.
            // La consulta y el guardado deben pertenecer a una sola transacción.
            return await strategy.ExecuteAsync(async () =>
            {
                // En un reintento, descartar cambios rastreados de la transacción anterior.
                _context.ChangeTracker.Clear();
                await using var tx = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);

                if (bloqueo.Activo)
                {
                    var cantidad = await ContarReservasEnConflictoAsync(bloqueo.Fecha, bloqueo.IdHora);
                    if (cantidad > 0)
                    {
                        ModelState.AddModelError(string.Empty, MensajeConflicto(cantidad)!);
                        return false;
                    }
                }

                if (esNuevo)
                    _context.Add(new BloqueoHorario
                    {
                        Fecha = bloqueo.Fecha,
                        IdHora = bloqueo.IdHora,
                        Motivo = bloqueo.Motivo,
                        Activo = bloqueo.Activo
                    });
                else
                    _context.Update(bloqueo);

                await _context.SaveChangesAsync();
                await tx.CommitAsync();
                return true;
            });
        }

        private async Task<int> ContarReservasEnConflictoAsync(DateTime? fecha, int? idHora)
        {
            if (!fecha.HasValue && !idHora.HasValue)
                return 0;

            var reservas = _context.Reservas.AsNoTracking().Where(r => r.Activa);

            if (fecha.HasValue)
            {
                var dia = fecha.Value.Date;
                reservas = reservas.Where(r => r.Fecha == dia);
            }
            else
            {
                // El bloqueo global por hora afecta todas las fechas futuras,
                // no las reservas históricas que ya se realizaron.
                var ahora = HorarioReservas.AhoraCostaRica;
                var hoy = ahora.Date;
                var horaActual = ahora.TimeOfDay;
                reservas = reservas.Where(r => r.Fecha > hoy
                    || (r.Fecha == hoy && r.HoraReserva.Hora >= horaActual));
            }

            if (idHora.HasValue)
            {
                var hora = idHora.Value;
                reservas = reservas.Where(r => r.IdHora == hora);
            }

            return await reservas.CountAsync();
        }

        private static string? MensajeConflicto(int cantidad) =>
            cantidad == 0 ? null
                : cantidad == 1
                    ? "Ya existe una reserva activa para la fecha u hora seleccionada. No se puede guardar el bloqueo."
                    : $"Ya existen {cantidad} reservas activas para la fecha u hora seleccionada. No se puede guardar el bloqueo.";

        // GET: BloqueoHorarios/Delete/5
        public async Task<IActionResult> Delete(int? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var bloqueoHorario = await _context.BloqueosHorarios
                .Include(b => b.HoraReserva)
                .FirstOrDefaultAsync(m => m.IdBloqueoHorario == id);
            if (bloqueoHorario == null)
            {
                return NotFound();
            }

            return View(bloqueoHorario);
        }

        // POST: BloqueoHorarios/Delete/5
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var bloqueoHorario = await _context.BloqueosHorarios.FindAsync(id);
            if (bloqueoHorario != null)
            {
                _context.BloqueosHorarios.Remove(bloqueoHorario);
            }

            await _context.SaveChangesAsync();
            return RedirectToAction(nameof(Index));
        }

        private bool BloqueoHorarioExists(int id)
        {
            return _context.BloqueosHorarios.Any(e => e.IdBloqueoHorario == id);
        }
    }
}
