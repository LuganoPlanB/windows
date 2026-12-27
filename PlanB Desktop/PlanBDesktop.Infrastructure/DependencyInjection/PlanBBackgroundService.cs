// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later

using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;

namespace PlanBDesktop.Infrastructure.DependencyInjection
{
    public abstract class PlanBBackgroundService : BackgroundService
    {
        protected Task ServiceStartTask;

        protected override Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!stoppingToken.IsCancellationRequested)
            {
                ServiceStartTask.Start();
            }

            return ServiceStartTask;
        }
    }
}
