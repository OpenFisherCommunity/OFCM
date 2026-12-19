// ofcm-gameserver —— 带 OFCM 扩展的主服务器入口。
//
// 主服的数据库、修复、监听、在线统计和停机顺序由 RF4SS 的 gamehost 统一管理。
// OFCM 只通过 hooks 安装迁移、Server Mod 和业务执行器。
package main

import (
	"context"
	"flag"
	"fmt"
	"log/slog"
	"os"
	"os/signal"
	"strings"
	"syscall"

	"rf4server/internal/buildinfo"
	"rf4server/internal/config"
	"rf4server/internal/gamehost"
	"rf4server/internal/gameserver"
	"rf4server/internal/logging"
	"rf4server/internal/ofcmgameserver"
	"rf4server/internal/ofcmhost"
	"rf4server/internal/ofcmmod"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
)

func attachRuntime(ctx context.Context, srv *gameserver.Server, sidecars []ofcmhost.Sidecar, log *slog.Logger) *ofcmhost.Runtime {
	// Built-in RPCs such as shop.buy also serve declarative packs with no sidecar.
	runtime := ofcmhost.NewRuntime(ctx, srv, sidecars, log)
	srv.SetRPCExecutor(runtime)
	if len(sidecars) > 0 {
		srv.SetRequestHook(runtime)
		srv.SetSessionObserver(runtime)
	}
	return runtime
}

func main() { os.Exit(run()) }

func run() int {
	configPath := flag.String("config", "config.yaml", "配置文件路径")
	flag.Parse()

	cfg, err := config.Load(*configPath)
	if err != nil {
		fmt.Fprintln(os.Stderr, "gameserver:", err)
		return 2
	}
	log := logging.New(cfg.Log.Level, cfg.Log.Format)
	log.Info("gameserver 启动",
		"version", buildinfo.Version, "commit", buildinfo.GitCommit,
		"env", cfg.Env, "tunnel", cfg.Game.Tunnel.Addr)
	wireStatus, err := gameserver.ConfigureConfigWire(cfg.Gateway.OFCM.ModsDirectory)
	if err != nil {
		log.Error("OFCM config_wire 配置无效", "err", err)
		return 1
	}
	if wireStatus.Warning != "" {
		log.Warn("OFCM config_wire 使用内嵌基线", "warning", wireStatus.Warning)
	} else if wireStatus.Source != "embedded" {
		log.Info("OFCM config_wire 已加载", "source", wireStatus.Source,
			"mod", wireStatus.ModID, "directory", wireStatus.Directory,
			"fingerprint", wireStatus.Fingerprint)
	} else {
		log.Info("OFCM config_wire 使用内嵌基线")
	}

	ctx, stop := signal.NotifyContext(context.Background(), os.Interrupt, syscall.SIGTERM)
	defer stop()

	if err := gamehost.Run(ctx, cfg, log, gameHooks(cfg.Gateway.OFCM.ModsDirectory, log)); err != nil {
		log.Error("gameserver 异常退出", "err", err)
		return 1
	}
	log.Info("gameserver 已退出")
	return 0
}

func gameHooks(modsDirectory string, log *slog.Logger) gamehost.Hooks {
	var installed []ofcmmod.Package
	return gamehost.Hooks{
		AfterMigrate: func(ctx context.Context, db *store.DB) error {
			if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
				return fmt.Errorf("OFCM 迁移失败: %w", err)
			}
			var err error
			installed, err = ofcmhost.InstallServerMods(ctx, db, modsDirectory, ofcmmod.ScanOptions{})
			if err != nil {
				return fmt.Errorf("OFCM Server Mod 安装失败: %w", err)
			}
			if len(installed) > 0 {
				ids := make([]string, 0, len(installed))
				for _, pkg := range installed {
					ids = append(ids, pkg.Manifest.ID)
				}
				log.Info("OFCM Server Mod 已安装", "mods", strings.Join(ids, ","))
			}
			return nil
		},
		ConfigureRuntime: func(_ context.Context, runtime gamehost.Runtime) (func(), error) {
			srv := runtime.Server
			srv.SetActionExecutor(ofcmgameserver.NewExecutor(srv))
			srv.EnableOfcmEquipmentRules()
			return nil, nil
		},
		BeforeServe: func(ctx context.Context, runtime gamehost.Runtime) (func(), error) {
			sidecars, err := ofcmhost.StartSidecars(ctx, installed, os.Stderr)
			if err != nil {
				return nil, fmt.Errorf("OFCM Server Mod sidecar 启动失败: %w", err)
			}
			mods := attachRuntime(ctx, runtime.Server, sidecars, log)
			if len(sidecars) > 0 {
				ids := make([]string, 0, len(sidecars))
				for _, sidecar := range sidecars {
					ids = append(ids, sidecar.ModID)
				}
				log.Info("OFCM Server Mod sidecar 已启动", "mods", strings.Join(ids, ","))
			}
			return func() {
				mods.Close()
				ofcmhost.CloseSidecars(sidecars)
			}, nil
		},
	}
}
