// ofcm-gateway —— 带 OFCM HTTP 扩展和准入策略的网关入口。
//
// 网关的端口、数据库、服务启动和停机顺序由 RF4SS 的 gatewayhost 统一管理。
// OFCM 只在 hooks 中装配自己的迁移、HTTP 扩展和 realtime 准入。
package main

import (
	"context"
	"flag"
	"fmt"
	"os"
	"os/signal"
	"syscall"

	"rf4server/internal/buildinfo"
	"rf4server/internal/config"
	"rf4server/internal/gateway"
	"rf4server/internal/gatewayhost"
	"rf4server/internal/logging"
	"rf4server/internal/ofcmcontent"
	"rf4server/internal/ofcmgateway"
	"rf4server/internal/ofcmschema"
	"rf4server/internal/store"
	"rf4server/internal/tunnel"
)

func main() { os.Exit(run()) }

func run() int {
	configPath := flag.String("config", "config.yaml", "配置文件路径")
	flag.Parse()

	cfg, err := config.Load(*configPath)
	if err != nil {
		fmt.Fprintln(os.Stderr, "gateway:", err)
		return 2
	}
	log := logging.New(cfg.Log.Level, cfg.Log.Format)
	log.Info("gateway 启动",
		"version", buildinfo.Version, "commit", buildinfo.GitCommit,
		"overlay_commit", buildinfo.OverlayCommit, "overlay_api", buildinfo.OverlayAPI,
		"env", cfg.Env,
		"login", cfg.Gateway.LoginAddr, "login_compat", cfg.Gateway.LoginCompatAddr,
		"realtime", cfg.Gateway.RealtimeAddr,
		"tunnel", cfg.Gateway.Tunnel.Addr)

	ctx, stop := signal.NotifyContext(context.Background(), os.Interrupt, syscall.SIGTERM)
	defer stop()

	hooks := gatewayhost.Hooks{
		AfterMigrate: func(ctx context.Context, db *store.DB) error {
			if err := ofcmschema.Apply(ctx, db.SQL); err != nil {
				return fmt.Errorf("OFCM 迁移失败: %w", err)
			}
			return nil
		},
		Configure: func(ctx context.Context, runtime gatewayhost.Runtime) (func(), error) {
			storage := gateway.NewSQLiteStore(runtime.DB, log)
			persistence := ofcmgateway.NewPersistence(runtime.DB)
			handler, err := ofcmgateway.New(cfg.Gateway.OFCM, persistence, storage, log)
			if err != nil {
				return nil, fmt.Errorf("OFCM HTTP 扩展构建失败: %w", err)
			}
			admission, err := ofcmgateway.NewAdmission(cfg.Gateway.OFCM, persistence)
			if err != nil {
				return nil, fmt.Errorf("OFCM 会话准入构建失败: %w", err)
			}
			runtime.Tunnel.SetServerEventSink(func(event tunnel.ServerEvent) {
				handler.PublishEvent(event.UserID, ofcmcontent.RPCEvent{
					EventID: event.EventID, ModID: event.ModID, Event: event.Event,
					Payload: event.Payload, ServerTime: event.ServerTime,
				})
			})
			runtime.Realtime.SetAdmissionHook(admission)
			handler.SetRPCForwarder(func(ctx context.Context, userID int64, request ofcmcontent.RPCRequest) (ofcmcontent.RPCResponse, error) {
				response, err := runtime.Tunnel.RequestRPC(ctx, tunnel.RPCRequest{
					ID: request.RequestID, UserID: userID, ModID: request.ModID,
					Method: request.Method, Payload: request.Payload,
				})
				return ofcmcontent.RPCResponse{
					RequestID: response.ID, OK: response.OK, Result: response.Result, Error: response.Error,
				}, err
			})
			runtime.Login.SetHTTPExtension(gateway.ChainHTTPExtensions(handler))
			return nil, nil
		},
	}

	if err := gatewayhost.Run(ctx, cfg, log, hooks); err != nil {
		log.Error("gateway 异常退出", "err", err)
		return 1
	}
	log.Info("gateway 已退出")
	return 0
}
