package main

import (
	"crypto/ed25519"
	"crypto/rand"
	"crypto/x509"
	"encoding/json"
	"encoding/pem"
	"flag"
	"fmt"
	"os"

	"rf4server/internal/ofcmsigning"
)

func main() {
	if len(os.Args) < 2 {
		usage()
	}
	switch os.Args[1] {
	case "keygen":
		keygen(os.Args[2:])
	case "sign":
		sign(os.Args[2:])
	case "verify":
		verify(os.Args[2:])
	default:
		usage()
	}
}

func usage() {
	fmt.Fprintln(os.Stderr, "usage: ofcm-sign <keygen|sign|verify> [flags]")
	os.Exit(2)
}

func keygen(args []string) {
	flags := flag.NewFlagSet("keygen", flag.ExitOnError)
	output := flags.String("out", "ofcm-signing-key.pem", "private key output path")
	flags.Parse(args)
	publicKey, privateKey, err := ed25519.GenerateKey(rand.Reader)
	must(err)
	der, err := x509.MarshalPKCS8PrivateKey(privateKey)
	must(err)
	data := pem.EncodeToMemory(&pem.Block{Type: "PRIVATE KEY", Bytes: der})
	must(os.WriteFile(*output, data, 0o600))
	printJSON(map[string]any{
		"privateKey": *output,
		"keyId":      ofcmsigning.KeyID(publicKey),
		"publicKey":  ofcmsigning.PublicKeyBase64(publicKey),
	})
}

func sign(args []string) {
	flags := flag.NewFlagSet("sign", flag.ExitOnError)
	directory := flags.String("dir", "", "Mod package directory")
	publisher := flags.String("publisher", "", "trusted publisher ID")
	keyPath := flags.String("key", "", "Ed25519 PKCS#8 private key PEM")
	flags.Parse(args)
	if *directory == "" || *publisher == "" || *keyPath == "" {
		flags.Usage()
		os.Exit(2)
	}
	key, err := loadPrivateKey(*keyPath)
	must(err)
	document, err := ofcmsigning.SignDirectory(*directory, *publisher, key)
	must(err)
	printJSON(document)
}

func verify(args []string) {
	flags := flag.NewFlagSet("verify", flag.ExitOnError)
	directory := flags.String("dir", "", "Mod package directory")
	trustPath := flags.String("trust", "", "trust store JSON path")
	flags.Parse(args)
	if *directory == "" || *trustPath == "" {
		flags.Usage()
		os.Exit(2)
	}
	trust, err := ofcmsigning.LoadTrustStore(*trustPath)
	must(err)
	result, err := ofcmsigning.VerifyDirectory(*directory, trust)
	printJSON(result)
	if err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(1)
	}
}

func loadPrivateKey(path string) (ed25519.PrivateKey, error) {
	data, err := os.ReadFile(path)
	if err != nil {
		return nil, err
	}
	block, _ := pem.Decode(data)
	if block == nil || block.Type != "PRIVATE KEY" {
		return nil, fmt.Errorf("invalid private key PEM")
	}
	key, err := x509.ParsePKCS8PrivateKey(block.Bytes)
	if err != nil {
		return nil, err
	}
	privateKey, ok := key.(ed25519.PrivateKey)
	if !ok {
		return nil, fmt.Errorf("private key is not Ed25519")
	}
	return privateKey, nil
}

func printJSON(value any) {
	data, err := json.MarshalIndent(value, "", "  ")
	must(err)
	fmt.Println(string(data))
}

func must(err error) {
	if err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(1)
	}
}
